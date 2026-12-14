using System.Net.Sockets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace LantanaGroup.Link.Shared.Application.Extensions;

public static class SqlServerRetryExtensions
{
    public static void EnableLinkSqlServerRetry(this SqlServerDbContextOptionsBuilder options, IConfiguration? configuration = null)
        => configuration.CreateLinkSqlServerRetryConfiguration()(options);

    public static Action<SqlServerDbContextOptionsBuilder> CreateLinkSqlServerRetryConfiguration(this IConfiguration? configuration)
    {
        const string countKey = "SqlServerRetry:MaxRetryCount";
        const string delayKey = "SqlServerRetry:MaxRetryDelaySeconds";

        var maxRetryCount = configuration?.GetValue<int?>(countKey) ?? 5;
        if (maxRetryCount < 0)
            throw new InvalidOperationException($"Configuration setting '{countKey}' must be zero or greater.");

        var maxRetryDelaySeconds = configuration?.GetValue<int?>(delayKey) ?? 10;
        if (maxRetryDelaySeconds < 0)
            throw new InvalidOperationException($"Configuration setting '{delayKey}' must be zero or greater.");

        var maxRetryDelay = TimeSpan.FromSeconds(maxRetryDelaySeconds);
        return options => options.ExecutionStrategy(dependencies =>
            new LinkSqlServerRetryingExecutionStrategy(dependencies, maxRetryCount, maxRetryDelay));
    }
}

internal sealed class LinkSqlServerRetryingExecutionStrategy(
    ExecutionStrategyDependencies dependencies, int maxRetryCount, TimeSpan maxRetryDelay)
    : SqlServerRetryingExecutionStrategy(dependencies, maxRetryCount, maxRetryDelay, errorNumbersToAdd: null)
{
    protected override bool ShouldRetryOn(Exception exception)
    {
        return base.ShouldRetryOn(exception) || IsTransientTokenAcquisitionFailure(exception);
    }

    private static bool IsTransientTokenAcquisitionFailure(Exception exception)
    {
        // SqlClient marks errors caught while acquiring a federated authentication token.
        if (exception is not SqlException sqlException ||
            !sqlException.Errors.Cast<SqlError>().Any(error => error.Number == 0 && error.Procedure == "AcquireToken"))
        {
            return false;
        }

        return HasTransientSocketFailure(exception.InnerException);
    }

    private static bool HasTransientSocketFailure(Exception? cause)
    {
        for (; cause is not null; cause = cause.InnerException)
        {
            if (cause is AggregateException aggregate)
                return aggregate.InnerExceptions.Any(HasTransientSocketFailure);

            if (cause is SocketException socketException &&
                socketException.SocketErrorCode is SocketError.TryAgain or SocketError.WouldBlock
                    or SocketError.TimedOut or SocketError.ConnectionReset or SocketError.ConnectionAborted
                    or SocketError.NetworkDown or SocketError.NetworkUnreachable or SocketError.HostUnreachable)
            {
                return true;
            }
        }

        return false;
    }

    protected override void OnRetry()
    {
        base.OnRetry();
        Dependencies.CurrentContext.Context.GetService<ILoggerFactory>()
            .CreateLogger<LinkSqlServerRetryingExecutionStrategy>()
            .LogWarning(ExceptionsEncountered[^1],
                "Retrying SQL Server operation. Retry {RetryAttempt} of {MaxRetryCount}.",
                ExceptionsEncountered.Count, MaxRetryCount);
    }
}
