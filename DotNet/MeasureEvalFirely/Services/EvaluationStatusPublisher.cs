using Confluent.Kafka;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.MeasureEvalFirely.Services;

/// <summary>
/// Tells Report that a patient's evaluation completed or failed. A status that cannot be sent is logged only: the
/// evaluation is not repeated for it. See dev-docs/report-status-events.md.
/// </summary>
public class EvaluationStatusPublisher(
    IProducer<ReportStatusUpdatedKey, ReportStatusUpdatedValue> producer,
    TimeProvider timeProvider,
    ILogger<EvaluationStatusPublisher> logger)
{
    public async Task PublishSuccessAsync(
        PatientEvaluationStatus status,
        QueryType phase,
        TimeSpan elapsed,
        Headers sourceHeaders,
        CancellationToken cancellationToken)
    {
        var timestamp = timeProvider.GetUtcNow();
        foreach (var reports in status.Reports.OrderBy(report => report.Position).GroupBy(report => report.ReportTrackingId))
        {
            var reportable = reports.Any(report => report.Reportable == true);
            if (phase == QueryType.Supplemental && !reportable)
            {
                // Completed in the initial phase.
                continue;
            }

            await SendAsync(
                new ReportStatusUpdatedValue
                {
                    ReportScheduleId = reports.Key,
                    PatientId = status.PatientId,
                    CorrelationId = status.CorrelationId,
                    Status = GetStage(phase),
                    IsSuccess = true,
                    Reportable = phase == QueryType.Initial ? reportable : null,
                    ProcessingTime = (long)elapsed.TotalMilliseconds,
                    Timestamp = timestamp
                },
                sourceHeaders,
                cancellationToken);
        }
    }

    public async Task PublishFailureAsync(
        string patientId,
        string correlationId,
        QueryType phase,
        IEnumerable<string> reportTrackingIds,
        Exception failure,
        TimeSpan elapsed,
        Headers sourceHeaders,
        CancellationToken cancellationToken)
    {
        var timestamp = timeProvider.GetUtcNow();
        foreach (var reportTrackingId in reportTrackingIds.Distinct())
        {
            await SendAsync(
                new ReportStatusUpdatedValue
                {
                    ReportScheduleId = reportTrackingId,
                    PatientId = patientId,
                    CorrelationId = correlationId,
                    Status = GetStage(phase),
                    IsSuccess = false,
                    ErrorMessage = $"Measure evaluation failed: {failure.GetType().Name}: {failure.Message.SanitizeForLog()}",
                    ProcessingTime = (long)elapsed.TotalMilliseconds,
                    Timestamp = timestamp
                },
                sourceHeaders,
                cancellationToken);
        }
    }

    private async Task SendAsync(ReportStatusUpdatedValue value, Headers sourceHeaders, CancellationToken cancellationToken)
    {
        var message = new Message<ReportStatusUpdatedKey, ReportStatusUpdatedValue>
        {
            Key = new ReportStatusUpdatedKey { ReportId = value.ReportScheduleId, PatientId = value.PatientId },
            Headers = EvaluationEventProducer.CreateHeaders(value.CorrelationId, sourceHeaders),
            Value = value
        };
        try
        {
            await producer.ProduceAsync(nameof(KafkaTopic.ReportStatusUpdated), message, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex,
                            "Failed to publish {Status} for report {ReportId}, correlation {CorrelationId}. The evaluation is not repeated for this.",
                            value.Status,
                            value.ReportScheduleId.SanitizeForLog(),
                            value.CorrelationId.SanitizeForLog());
        }
    }

    private static PatientReportingStatus GetStage(QueryType phase)
    {
        return phase == QueryType.Initial
            ? PatientReportingStatus.InitialEvaluation
            : PatientReportingStatus.SupplementalEvaluation;
    }
}
