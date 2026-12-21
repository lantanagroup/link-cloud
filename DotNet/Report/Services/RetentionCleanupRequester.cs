using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Report.Services;

/// <summary>
/// Selects the reports past a run's cutoff, and records, publishes and marks sent a cleanup for each batch.
/// Scheduled and manual runs share it. See dev-docs/retention-check.md.
/// </summary>
/// <remarks>
/// A cleanup is recorded before it is published and marked sent only after the broker accepts it, so a crash in
/// between leaves a cleanup that was never sent, not a request with no record.
/// </remarks>
public class RetentionCleanupRequester : IRetentionCleanupRequester
{
    private readonly RetentionCheckSettings _settings;
    private readonly IRetentionEligibilityQuery _eligibilityQuery;
    private readonly IRetentionCleanupManager _cleanupManager;
    private readonly IRetentionCheckRequestedPublisher _publisher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RetentionCleanupRequester> _logger;

    /// <summary>
    /// Creates the requester.
    /// </summary>
    public RetentionCleanupRequester(RetentionCheckSettings settings,
                                     IRetentionEligibilityQuery eligibilityQuery,
                                     IRetentionCleanupManager cleanupManager,
                                     IRetentionCheckRequestedPublisher publisher,
                                     TimeProvider timeProvider,
                                     ILogger<RetentionCleanupRequester> logger)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _eligibilityQuery = eligibilityQuery ?? throw new ArgumentNullException(nameof(eligibilityQuery));
        _cleanupManager = cleanupManager ?? throw new ArgumentNullException(nameof(cleanupManager));
        _publisher = publisher ?? throw new ArgumentNullException(nameof(publisher));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<RetentionRunOutcome> RequestAsync(RetentionRunRequest run,
                                                        CancellationToken cancellationToken,
                                                        CancellationToken batchCancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var cleanups = 0;
        var reports = 0;
        var skipped = 0;
        var seen = new HashSet<Guid>();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var batch = await _eligibilityQuery.FindAsync(run.CutoffDateTime,
                                                          _settings.MaxReportsPerCleanup,
                                                          cancellationToken);
            if (batch.Count == 0)
            {
                return new RetentionRunOutcome(cleanups, reports, skipped);
            }

            // Every report in a batch leaves None or is recorded failed, which ends the run, so seeing one again
            // means the loop would never end.
            if (batch.Any(r => !seen.Add(r.ReportScheduleId)))
            {
                _logger.LogError(
                    "Retention run {RunId} stopped: a report it had already handled was selected again, so its " +
                    "retention status did not change.",
                    run.RunId);

                return new RetentionRunOutcome(cleanups,
                                               reports,
                                               skipped,
                                               "A report the run had already handled was selected again.");
            }

            var creation = await _cleanupManager.CreateAsync(BuildRequest(run, batch), batchCancellationToken);
            skipped += creation.SkippedReportScheduleIds.Count;

            if (creation.Request is null)
            {
                if (creation.Status == RetentionCleanupStatus.Failed)
                {
                    // Every further batch would be recorded failed the same way, and its reports stay None.
                    _logger.LogWarning(
                        "Retention run {RunId} stopped after cleanup {RetentionCleanupId} was recorded Failed " +
                        "without a request: {FailureReason}",
                        run.RunId,
                        creation.RetentionCleanupId,
                        creation.FailureReason.SanitizeForLog());

                    return new RetentionRunOutcome(cleanups,
                                                   reports,
                                                   skipped,
                                                   creation.FailureReason ?? "The cleanup was recorded Failed.");
                }

                continue;
            }

            await PublishAsync(creation, batchCancellationToken);

            cleanups++;
            reports += creation.IncludedReportScheduleIds.Count;
        }
    }

    private async Task PublishAsync(RetentionCleanupCreation creation, CancellationToken cancellationToken)
    {
        var retentionCleanupId = creation.RetentionCleanupId!.Value;

        try
        {
            await _publisher.PublishAsync(creation.Request!, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex,
                "Retention cleanup {RetentionCleanupId} was recorded but its request could not be published; it " +
                "stays unsent until it is re-sent.",
                retentionCleanupId);

            throw;
        }

        await _cleanupManager.RecordSentAsync(retentionCleanupId, _timeProvider.GetUtcNow(), cancellationToken);
    }

    private static RetentionCleanupRequest BuildRequest(RetentionRunRequest run,
                                                        IReadOnlyList<RetentionEligibleReport> batch)
    {
        return new RetentionCleanupRequest
        {
            RunId = run.RunId,
            InitiatedBy = run.InitiatedBy,
            InitiatedByUserId = run.InitiatedByUserId,
            InitiatedByUserName = run.InitiatedByUserName,
            Mode = RetentionMode.Scrub,
            CutoffDateTime = run.CutoffDateTime,
            Reports = batch
                .Select(r => new RetentionCleanupRequestReport
                {
                    ReportScheduleId = r.ReportScheduleId,
                    FacilityId = r.FacilityId,
                    RetentionWindow = new RetentionWindow
                    {
                        Unit = run.Window.Unit,
                        Count = run.Window.Count
                    },
                    CutoffDateTime = run.CutoffDateTime
                })
                .ToList()
        };
    }
}
