using System.Text;
using Confluent.Kafka;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Settings;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using LantanaGroup.Link.Shared.Settings;

namespace LantanaGroup.Link.Report.KafkaProducers;

/// <summary>
/// Publishes Report's own reply to a retention request on <c>RetentionCheckComplete</c>, and builds the
/// results it carries. See dev-docs/retention-report-participant.md.
/// </summary>
public class RetentionCheckCompleteProducer
{
    private readonly IProducer<string, RetentionCheckCompleteValue> _producer;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Creates the producer.
    /// </summary>
    public RetentionCheckCompleteProducer(IProducer<string, RetentionCheckCompleteValue> producer,
                                          TimeProvider timeProvider)
    {
        _producer = producer ?? throw new ArgumentNullException(nameof(producer));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <summary>
    /// Publishes the reply, keyed by the cleanup id as the request is, and waits for the broker to
    /// acknowledge it. A delivery failure throws, so the caller never commits an unanswered request.
    /// </summary>
    public async Task SendAsync(string retentionCleanupId,
                                List<RetentionReportResult> results,
                                CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(retentionCleanupId);
        ArgumentNullException.ThrowIfNull(results);

        var message = new Message<string, RetentionCheckCompleteValue>
        {
            Key = retentionCleanupId,
            Value = new RetentionCheckCompleteValue
            {
                RetentionCleanupId = retentionCleanupId,
                ServiceName = ReportConstants.RetentionParticipantServiceName,
                CompletedDateTime = _timeProvider.GetUtcNow(),
                Reports = results
            },
            Headers = new Headers
            {
                { KafkaConstants.HeaderConstants.CorrelationId, Encoding.UTF8.GetBytes(retentionCleanupId) }
            }
        };

        await _producer.ProduceAsync(nameof(KafkaTopic.RetentionCheckComplete), message, cancellationToken);
    }

    /// <summary>
    /// The result for a report that was finished, whether or not anything was left to delete.
    /// </summary>
    public RetentionReportResult Completed(string reportScheduleId, long recordsAffected)
    {
        return new RetentionReportResult
        {
            ReportScheduleId = reportScheduleId,
            Status = RetentionResultStatus.Completed,
            RecordsAffected = recordsAffected,
            CompletedDateTime = _timeProvider.GetUtcNow()
        };
    }

    /// <summary>
    /// The result for a report that could not be finished, with the number deleted before the failure.
    /// </summary>
    public RetentionReportResult Failed(string reportScheduleId, long recordsAffected, string errorMessage)
    {
        return new RetentionReportResult
        {
            ReportScheduleId = reportScheduleId,
            Status = RetentionResultStatus.Failed,
            RecordsAffected = recordsAffected,
            ErrorMessage = errorMessage,
            CompletedDateTime = _timeProvider.GetUtcNow()
        };
    }

    /// <summary>
    /// What a reply says went wrong: a fixed description and the exception's type. Never the exception's own
    /// message, because storage errors quote file names, which contain patient ids.
    /// </summary>
    public static string ErrorMessage(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure is ReportScrubException scrub)
        {
            return scrub.InnerException is null
                ? scrub.Message
                : $"{scrub.Message}: {TypeName(scrub.InnerException)}";
        }

        return $"Processing the retention request failed: {TypeName(failure)}";
    }

    // The storage client wraps the failures of all its attempts; the first one says what went wrong.
    private static string TypeName(Exception failure)
    {
        return (failure is AggregateException { InnerException: { } first } ? first : failure).GetType().Name;
    }
}
