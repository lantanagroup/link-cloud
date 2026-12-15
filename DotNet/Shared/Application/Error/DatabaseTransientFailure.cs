using System.Collections;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LantanaGroup.Link.Shared.Application.Error;

/// <summary>
/// Classifies database failures for consumers. A connection failure is transient and can be retried.
/// A constraint or data error is permanent.
/// </summary>
public static class DatabaseTransientFailure
{
    // These numbers arrive below severity 20 and are still connection or lock failures, not bad data.
    // -2 is a command timeout. -1 and 35 are the TCP provider errors a stopped SQL Server raises.
    // 1205 is a deadlock victim.
    private static readonly HashSet<int> TransientNumbers =
    [
        -2, -1, 20, 35, 64, 121, 233, 1205,
        4060, 10053, 10054, 10060, 10928, 10929, 11001,
        40197, 40501, 40613, 49918, 49919, 49920
    ];

    public static bool IsTransient(Exception? exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is TimeoutException or RetryLimitExceededException)
            {
                return true;
            }

            if (IsTransientSql(current))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsPermanentDatabaseFailure(Exception? exception)
    {
        if (exception == null || IsTransient(exception))
        {
            return false;
        }

        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is DbUpdateException || IsSqlException(current))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTransientSql(Exception exception)
    {
        if (!IsSqlException(exception))
        {
            return false;
        }

        var message = exception.Message ?? string.Empty;
        if (message.Contains("network-related or instance-specific", StringComparison.OrdinalIgnoreCase)
            || message.Contains("transport-level error", StringComparison.OrdinalIgnoreCase)
            || message.Contains("server was not found or was not accessible", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IsTransientSqlNumber(exception))
        {
            return true;
        }

        if (exception.GetType().GetProperty("Errors")?.GetValue(exception) is not IEnumerable errors)
        {
            return false;
        }

        foreach (var error in errors)
        {
            if (error != null && IsTransientSqlNumber(error))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTransientSqlNumber(object error)
    {
        var number = ReadInt(error, "Number");
        var severity = ReadInt(error, "Class");
        return severity >= 20 || TransientNumbers.Contains(number);
    }

    private static bool IsSqlException(Exception exception)
    {
        var name = exception.GetType().FullName;
        return name is "Microsoft.Data.SqlClient.SqlException" or "System.Data.SqlClient.SqlException";
    }

    private static int ReadInt(object target, string property)
    {
        var value = target.GetType().GetProperty(property)?.GetValue(target);
        return value == null ? 0 : Convert.ToInt32(value);
    }
}
