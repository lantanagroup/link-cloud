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
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared;

[Trait("Category", "UnitTests")]
public class SqlServerEntraRetryTests
{
    [Fact]
    public async Task TransientTokenFailure_RetriesTheOpenAndRecovers()
    {
        var failure = CreateSqlException(await SimulateEntraTransportFailureAsync());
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

    private static async Task<AuthenticationFailedException> SimulateEntraTransportFailureAsync()
    {
        using var http = new HttpClient(new ResetTokenRequest());
        var options = new ClientSecretCredentialOptions
        {
            DisableInstanceDiscovery = true,
            Transport = new HttpClientTransport(http),
            Retry = { MaxRetries = 0 }
        };
        var credential = new ClientSecretCredential(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(),
            "unused-test-secret", options);

        return await Assert.ThrowsAsync<AuthenticationFailedException>(async () =>
        {
            await credential.GetTokenAsync(new TokenRequestContext(["https://database.windows.net/.default"]));
        });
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

    private sealed class ResetTokenRequest : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromException<HttpResponseMessage>(new HttpRequestException("Simulated connection reset.",
                new SocketException((int)SocketError.ConnectionReset)));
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
