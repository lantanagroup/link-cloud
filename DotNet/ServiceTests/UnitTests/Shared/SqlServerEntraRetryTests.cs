using System.Data.Common;
using System.Net.Sockets;
using System.Reflection;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Identity;
using LantanaGroup.Link.Shared.Application.Extensions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared;

[Trait("Category", "UnitTests")]
public class SqlServerEntraRetryTests
{
    [Theory]
    [InlineData(null, null, 5, 10)]
    [InlineData("0", null, 0, 10)]
    [InlineData(null, "2", 5, 2)]
    [InlineData("3", "0", 3, 0)]
    public void RetrySettingsOverrideDefaultsIndependently(string? count, string? delay, int expectedCount, int expectedDelay)
    {
        var settings = new Dictionary<string, string?>();
        if (count is not null)
            settings["SqlServerRetry:MaxRetryCount"] = count;
        if (delay is not null)
            settings["SqlServerRetry:MaxRetryDelaySeconds"] = delay;

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var options = new DbContextOptionsBuilder()
            .UseSqlServer("Server=unused.invalid;Integrated Security=True;", sql => sql.EnableLinkSqlServerRetry(configuration))
            .Options;
        using var context = new DbContext(options);

        var strategy = Assert.IsAssignableFrom<ExecutionStrategy>(context.Database.CreateExecutionStrategy());
        Assert.Equal(expectedCount, strategy.MaxRetryCount);
        Assert.Equal(TimeSpan.FromSeconds(expectedDelay), strategy.MaxRetryDelay);
    }

    [Theory]
    [InlineData("SqlServerRetry:MaxRetryCount")]
    [InlineData("SqlServerRetry:MaxRetryDelaySeconds")]
    public void NegativeRetrySettingFailsBeforeDbContextConfiguration(string key)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = "-1" })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(() => configuration.CreateLinkSqlServerRetryConfiguration());

        Assert.Contains(key, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransientTokenFailure_RetriesTheOpenAndRecovers(bool aggregate)
    {
        var failure = CreateSqlException(await SimulateEntraTransportFailureAsync(aggregate));
        var openings = new ConnectionOpenFault(failure, failingAttempts: 1);
        using var warnings = new RetryWarnings();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(warnings));
        await using var context = CreateContext(openings, loggerFactory);

        await context.Database.OpenConnectionAsync();

        Assert.Equal(2, openings.Attempts);
        Assert.Equal(new[] { 1 }, warnings.Attempts);
    }

    [Fact]
    public async Task PersistentTokenFailure_StopsAfterFiveRetriesAndPreservesTheCause()
    {
        var failure = CreateSqlException(await SimulateEntraTransportFailureAsync());
        var openings = new ConnectionOpenFault(failure);
        using var warnings = new RetryWarnings();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(warnings));
        await using var context = CreateContext(openings, loggerFactory);

        var exhausted = await Assert.ThrowsAsync<RetryLimitExceededException>(
            () => context.Database.OpenConnectionAsync());

        Assert.Same(failure, exhausted.InnerException);
        Assert.Equal(6, openings.Attempts);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, warnings.Attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PermanentFailureOrSocketFailureWithoutTokenMarker_FailsImmediately(bool unmarkedSocketFailure)
    {
        var failure = unmarkedSocketFailure
            ? CreateSqlException(await SimulateEntraTransportFailureAsync(), procedure: "Other")
            : CreateSqlException(new AuthenticationFailedException("Simulated invalid client secret."));
        var openings = new ConnectionOpenFault(failure);
        using var warnings = new RetryWarnings();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(warnings));
        await using var context = CreateContext(openings, loggerFactory);

        var thrown = await Assert.ThrowsAsync<SqlException>(() => context.Database.OpenConnectionAsync());

        Assert.Same(failure, thrown);
        Assert.Equal(1, openings.Attempts);
        Assert.Empty(warnings.Attempts);
    }

    private static DbContext CreateContext(ConnectionOpenFault openings, ILoggerFactory loggerFactory)
    {
        var options = new DbContextOptionsBuilder()
            .UseSqlServer("Server=unused.invalid;Database=unused;Integrated Security=True;",
                sql => sql.EnableLinkSqlServerRetry())
            .UseLoggerFactory(loggerFactory)
            .AddInterceptors(openings)
            .Options;
        return new DbContext(options);
    }

    private static async Task<AuthenticationFailedException> SimulateEntraTransportFailureAsync(bool aggregate = false)
    {
        using var handler = new ResetTokenRequest(aggregate);
        using var http = new HttpClient(handler);
        var options = new ClientSecretCredentialOptions
        {
            DisableInstanceDiscovery = true,
            Transport = new HttpClientTransport(http),
            Retry = { MaxRetries = aggregate ? 1 : 0, Mode = RetryMode.Fixed, Delay = TimeSpan.FromMilliseconds(1) }
        };
        var credential = new ClientSecretCredential(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(),
            "unused-test-secret", options);

        var failure = await Assert.ThrowsAsync<AuthenticationFailedException>(async () =>
        {
            await credential.GetTokenAsync(new TokenRequestContext(["https://database.windows.net/.default"]));
        });
        Assert.Equal(aggregate ? 2 : 1, handler.Attempts);
        return failure;
    }

    internal static SqlException CreateSqlException(Exception cause, string procedure = "AcquireToken", int number = 0)
    {
        // SqlClient builds this wrapper after fed-auth fails. Its exception constructors are internal.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var errorConstructor = typeof(SqlError).GetConstructor(flags, binder: null,
            [typeof(int), typeof(byte), typeof(byte), typeof(string), typeof(string), typeof(string),
                typeof(int), typeof(Exception)], modifiers: null)!;
        var error = errorConstructor.Invoke([number, (byte)0, (byte)20, "local-test", cause.Message, procedure, 0, null]);
        var errors = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        typeof(SqlErrorCollection).GetMethod("Add", flags)!.Invoke(errors, [error]);
        var exceptionConstructor = typeof(SqlException).GetConstructor(flags, binder: null,
            [typeof(string), typeof(SqlErrorCollection), typeof(Exception), typeof(Guid)], modifiers: null)!;
        return (SqlException)exceptionConstructor.Invoke([cause.Message, errors, cause, Guid.NewGuid()]);
    }

    private sealed class ResetTokenRequest(bool aggregate) : HttpMessageHandler
    {
        public int Attempts { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromException<HttpResponseMessage>(++Attempts == 1 && aggregate
                ? new HttpRequestException("Simulated connection error without a socket cause.")
                : new HttpRequestException("Simulated connection reset.", new SocketException((int)SocketError.ConnectionReset)));
    }

    private sealed class ConnectionOpenFault(SqlException failure, int failingAttempts = int.MaxValue)
        : DbConnectionInterceptor
    {
        public int Attempts { get; private set; }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (++Attempts <= failingAttempts)
                throw failure;

            // Report recovery to EF without opening a real SQL connection.
            return ValueTask.FromResult(InterceptionResult.Suppress());
        }
    }

    private sealed class RetryWarnings : ILoggerProvider, ILogger
    {
        public List<int> Attempts { get; } = [];

        public ILogger CreateLogger(string categoryName)
            => categoryName.EndsWith(".LinkSqlServerRetryingExecutionStrategy", StringComparison.Ordinal)
                ? this : NullLogger.Instance;

        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel) && state is IReadOnlyList<KeyValuePair<string, object?>> properties)
                Attempts.Add((int)properties.Single(property => property.Key == "RetryAttempt").Value!);
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public void Dispose() { }
    }
}
