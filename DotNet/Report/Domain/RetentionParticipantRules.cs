using System.Data.Common;
using System.Text;
using Azure;
using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Settings;

namespace LantanaGroup.Link.Report.Domain;

/// <summary>
/// Which failures of a retention request are retried, and when the retries have run out.
/// See dev-docs/retention-report-participant.md.
/// </summary>
public static class RetentionParticipantRules
{
    /// <summary>
    /// Whether the failure would hit every report in the request, such as storage or the database being
    /// unreachable, so that the request is retried as a whole instead of failing one report.
    /// </summary>
    /// <remarks>
    /// The cause can be anywhere in the chain. The storage client reports an outage as an
    /// <see cref="AggregateException"/> with one failure per attempt, and its own network timeout as a
    /// cancellation, so check for a shutdown before calling this. Any database error counts: the only
    /// query reads one row by its key, which cannot fail because of the report.
    /// </remarks>
    public static bool IsRequestWide(Exception? failure)
    {
        return failure switch
        {
            null => false,
            RequestFailedException storage when storage.Status is 0 or 408 or 429 or >= 500 => true,
            DbException or HttpRequestException or IOException or TimeoutException => true,
            OperationCanceledException => true,
            AggregateException aggregate => aggregate.InnerExceptions.Any(IsRequestWide),
            _ => IsRequestWide(failure.InnerException)
        };
    }

    /// <summary>
    /// Whether a request with these headers has no retry left. Matches the shared <c>RetryListener</c>,
    /// which dead-letters a request once its retry count is above the number of configured waits: a request
    /// already at that number would be dead-lettered if it were retried again.
    /// </summary>
    public static bool IsLastAttempt(Headers? headers, ConsumerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var allowedRetries = settings.DisableRetryConsumer ? 0 : settings.ConsumerRetryDuration?.Count ?? 0;

        return RetryCount(headers) >= allowedRetries;
    }

    private static int RetryCount(Headers? headers)
    {
        if (headers is null || !headers.TryGetLastBytes(KafkaConstants.HeaderConstants.RetryCount, out var value))
        {
            return 0;
        }

        return int.TryParse(Encoding.UTF8.GetString(value), out var count) ? count : 0;
    }
}
