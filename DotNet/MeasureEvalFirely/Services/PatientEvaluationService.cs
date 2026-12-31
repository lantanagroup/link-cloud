using System.Diagnostics;
using Confluent.Kafka;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Data;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;
using LantanaGroup.Link.MeasureEvalFirely.Measurement;
using LantanaGroup.Link.MeasureEvalFirely.Messages;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Services.ResourceCache;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.EntityFrameworkCore;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.MeasureEvalFirely.Services;

/// <summary>
/// Evaluates one ResourcesNormalized message, with the outcomes MeasureEval has:
/// initial and reportable requests the supplemental data, initial and not reportable ends the patient's report, and
/// supplemental stores the patient's .mr file.
/// </summary>
public class PatientEvaluationService(
    MeasureEvalFirelyDbContext database,
    IResourceCache resourceCache,
    CompiledMeasureCache measures,
    PatientPayloadStore payloads,
    EvaluationEventProducer events,
    EvaluationStatusPublisher statusPublisher,
    EvaluationMeasurement measurement,
    ILogger<PatientEvaluationService> logger)
{
    /// <summary>
    /// Evaluates the message. Can be repeated: the resources stay in the cache unless everything succeeded.
    /// </summary>
    public async Task EvaluateAsync(EvaluationRequest request, Headers headers, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var (resources, parseTime) = await ReadResourcesAsync(request.CorrelationId, cancellationToken);
        if (resources.Count == 0)
        {
            logger.LogWarning("The cache has no resources for correlation {CorrelationId}, in Redis or in blob storage.",
                              request.CorrelationId.SanitizeForLog());
        }

        var status = await FindStatusAsync(request.FacilityId, request.CorrelationId, cancellationToken);
        if (status is null)
        {
            status = CreateStatus(request);
            database.PatientEvaluationStatuses.Add(status);
        }

        if (request.Phase == QueryType.Initial)
        {
            await EvaluateInitialAsync(request, status, resources, parseTime, headers, cancellationToken);
        }
        else
        {
            await EvaluateSupplementalAsync(status, resources, parseTime, headers, cancellationToken);
        }

        await statusPublisher.PublishSuccessAsync(
            status, request.Phase, Stopwatch.GetElapsedTime(started), headers, cancellationToken);

        var needsSupplementalData = request.Phase == QueryType.Initial && IsReportable(status);
        if (!needsSupplementalData)
        {
            await DeleteCachedResourcesAsync(request.CorrelationId, cancellationToken);
        }
    }

    /// <summary>
    /// Reports a message that will not be tried again, and releases its resources.
    /// </summary>
    public async Task FailAsync(
        string? facilityId,
        ResourcesNormalizedValue? message,
        Exception failure,
        TimeSpan elapsed,
        Headers headers,
        CancellationToken cancellationToken)
    {
        // Without these there is no patient whose status could be set.
        if (string.IsNullOrWhiteSpace(message?.PatientId)
            || string.IsNullOrWhiteSpace(message.CacheKey)
            || !EvaluationRequest.TryReadPhase(message.QueryType, out var phase))
        {
            return;
        }

        try
        {
            var reportTrackingIds = await GetFailedReportsAsync(facilityId, message, phase, cancellationToken);
            await statusPublisher.PublishFailureAsync(
                message.PatientId, message.CacheKey, phase, reportTrackingIds, failure, elapsed, headers, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The database may be the reason for the failure. The message still has to reach the error topic.
            logger.LogError(ex, "Could not report the failed evaluation of correlation {CorrelationId}.",
                            message.CacheKey.SanitizeForLog());
        }
    }

    /// <summary>
    /// Removes a patient's resources from the cache. A failure is logged only: they expire.
    /// </summary>
    public async Task DeleteCachedResourcesAsync(string correlationId, CancellationToken cancellationToken)
    {
        try
        {
            await resourceCache.DeleteAsync([correlationId], cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Could not remove the cached resources of correlation {CorrelationId}.",
                            correlationId.SanitizeForLog());
        }
    }

    private async Task<(List<DomainResource> Resources, TimeSpan ParseTime)> ReadResourcesAsync(
        string correlationId,
        CancellationToken cancellationToken)
    {
        using var parsing = measurement.IsEnabled ? CachedResourceParser.Measure() : null;
        var read = await resourceCache.GetWithSourceAsync(correlationId, cancellationToken);
        return (read.Resources, parsing?.Elapsed ?? TimeSpan.Zero);
    }

    private async Task EvaluateInitialAsync(
        EvaluationRequest request,
        PatientEvaluationStatus status,
        List<DomainResource> resources,
        TimeSpan parseTime,
        Headers headers,
        CancellationToken cancellationToken)
    {
        foreach (var report in status.Reports.OrderBy(report => report.Position))
        {
            var measureReport = resources.Count == 0 ? null : Evaluate(status, report, QueryType.Initial, resources, parseTime);
            report.Reportable = measureReport is not null && ReportabilityRule.IsReportable(measureReport);
            if (report.Reportable == false)
            {
                var measureReportId = measureReport?.Id ?? Guid.NewGuid().ToString();
                await events.ReportGeneratedAsync(status, report, measureReportId, null, headers, cancellationToken);
            }
        }

        status.ModifiedDate = DateTime.UtcNow;
        await database.SaveChangesAsync(cancellationToken);

        // After the save: the supplemental message needs to find the status.
        if (IsReportable(status))
        {
            await events.RequestSupplementalDataAsync(request, headers, cancellationToken);
        }
    }

    private async Task EvaluateSupplementalAsync(
        PatientEvaluationStatus status,
        List<DomainResource> resources,
        TimeSpan parseTime,
        Headers headers,
        CancellationToken cancellationToken)
    {
        if (!IsReportable(status))
        {
            logger.LogWarning("Correlation {CorrelationId} has no reportable report from an initial evaluation. Nothing to evaluate.",
                              status.CorrelationId.SanitizeForLog());
        }

        foreach (var report in status.Reports.Where(report => report.Reportable == true).OrderBy(report => report.Position))
        {
            if (resources.Count == 0)
            {
                throw new InvalidOperationException("There are no resources for the supplemental evaluation.");
            }

            var measureReport = Evaluate(status, report, QueryType.Supplemental, resources, parseTime);
            var payload = await payloads.StoreAsync(status.PatientId, report, measureReport, cancellationToken);
            await events.ReportGeneratedAsync(status, report, measureReport.Id!, payload, headers, cancellationToken);
        }
    }

    private MeasureReport Evaluate(
        PatientEvaluationStatus status,
        PatientEvaluationReport report,
        QueryType phase,
        List<DomainResource> resources,
        TimeSpan parseTime)
    {
        var measure = measures.Get(report.ReportType);
        return measurement.Run(
            () => MeasureEvaluator.Evaluate(measure, report.StartDate, report.EndDate, status.PatientId, resources),
            status,
            report.ReportType,
            phase,
            resources.Count,
            parseTime);
    }

    private Task<PatientEvaluationStatus?> FindStatusAsync(string facilityId, string correlationId, CancellationToken cancellationToken)
    {
        return database.PatientEvaluationStatuses
                       .Include(status => status.Reports)
                       .SingleOrDefaultAsync(
                           status => status.FacilityId == facilityId && status.CorrelationId == correlationId,
                           cancellationToken);
    }

    private async Task<IReadOnlyList<string>> GetFailedReportsAsync(
        string? facilityId,
        ResourcesNormalizedValue message,
        QueryType phase,
        CancellationToken cancellationToken)
    {
        if (phase == QueryType.Initial)
        {
            return (message.ScheduledReports ?? []).Select(report => report?.ReportTrackingId)
                                                   .OfType<string>()
                                                   .Where(id => !string.IsNullOrWhiteSpace(id))
                                                   .ToList();
        }

        // The other reports of the patient were already completed as not reportable.
        return await database.PatientEvaluationStatuses
                             .Where(status => status.FacilityId == facilityId && status.CorrelationId == message.CacheKey)
                             .SelectMany(status => status.Reports)
                             .Where(report => report.Reportable == true)
                             .Select(report => report.ReportTrackingId)
                             .ToListAsync(cancellationToken);
    }

    private static bool IsReportable(PatientEvaluationStatus status)
    {
        return status.Reports.Any(report => report.Reportable == true);
    }

    private static PatientEvaluationStatus CreateStatus(EvaluationRequest request)
    {
        var reports = request.ScheduledReports.SelectMany(
            schedule => schedule.ReportTypes,
            (schedule, reportType) => (Schedule: schedule, ReportType: reportType));
        var now = DateTime.UtcNow;
        return new PatientEvaluationStatus
        {
            FacilityId = request.FacilityId,
            CorrelationId = request.CorrelationId,
            PatientId = request.PatientId,
            ReportableEvent = request.ReportableEvent,
            CreatedDate = now,
            ModifiedDate = now,
            Reports = reports.Select((report, position) => new PatientEvaluationReport
            {
                Position = position,
                ReportType = report.ReportType,
                StartDate = report.Schedule.StartDate,
                EndDate = report.Schedule.EndDate,
                Frequency = report.Schedule.Frequency.ToString(),
                ReportTrackingId = report.Schedule.ReportTrackingId!
            }).ToList()
        };
    }
}
