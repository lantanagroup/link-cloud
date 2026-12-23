using System.Diagnostics;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Report.Services;

/// <summary>
/// The scheduled retention check: re-sends unanswered requests, then records and requests a cleanup for every
/// report past the retention window, in batches. A re-send failure is logged and does not stop the new
/// cleanups. See dev-docs/retention-check.md.
/// </summary>
/// <remarks>
/// <para>
/// The cutoff is computed once per run, and every cleanup the run creates shares it and the run id.
/// </para>
/// <para>
/// A replayed or recovered run is safe: the cleanup manager claims only reports still <c>None</c>, so a report
/// already put in a cleanup is never selected again. A cleanup is recorded before it is published and marked
/// sent only after the broker accepts it, so a crash in between leaves a cleanup that was never sent, not a
/// request with no record.
/// </para>
/// </remarks>
public class RetentionCheck : IRetentionCheckWorker
{
    /// <summary>
    /// The initiator recorded on a scheduled cleanup, the convention audit events already use.
    /// </summary>
    public const string SystemUser = "SystemUser";

    private readonly RetentionCheckSettings _settings;
    private readonly IRetentionPendingResender _resender;
    private readonly IRetentionCleanupRequester _requester;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RetentionCheck> _logger;

    /// <summary>
    /// Creates the retention check.
    /// </summary>
    public RetentionCheck(RetentionCheckSettings settings,
                          IRetentionPendingResender resender,
                          IRetentionCleanupRequester requester,
                          TimeProvider timeProvider,
                          ILogger<RetentionCheck> logger)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _resender = resender ?? throw new ArgumentNullException(nameof(resender));
        _requester = requester ?? throw new ArgumentNullException(nameof(requester));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Runs one scheduled retention check. Does nothing but log an error when the retention settings are
    /// invalid.
    /// </summary>
    public async Task RunAsync(RetentionCheckRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        if (!_settings.IsValid)
        {
            _logger.LogError(
                "No retention check ran for the firing due at {ScheduledFireTimeUtc:O}, because the retention " +
                "check settings are invalid: {Errors}",
                run.ScheduledFireTimeUtc,
                string.Join(" ", _settings.Errors).SanitizeForLog());

            return;
        }

        using var activity = ServiceActivitySource.Instance?
            .StartActivity($"{nameof(RetentionCheck)}.Run");

        var stopwatch = Stopwatch.StartNew();
        var runId = RetentionRunIds.For(run.ScheduledFireTimeUtc);
        activity?.SetTag("retention.run_id", runId);

        await ResendAsync(run, runId, cancellationToken);

        var window = _settings.Window!;
        var cutoff = RetentionCutoff.From(_timeProvider.GetUtcNow(), window);
        activity?.SetTag("retention.cutoff", cutoff.ToString("O"));

        var request = new RetentionRunRequest
        {
            RunId = runId,
            Window = window,
            CutoffDateTime = cutoff,
            InitiatedBy = RetentionInitiatedBy.Scheduled,
            InitiatedByUserId = SystemUser,
            InitiatedByUserName = SystemUser
        };
        var outcome = await _requester.RequestAsync(request, cancellationToken, cancellationToken);

        activity?.SetTag("retention.cleanups", outcome.CleanupCount);
        activity?.SetTag("retention.reports", outcome.ReportCount);

        _logger.LogInformation(
            "Retention check for run {RunId} finished in {ElapsedMilliseconds} ms: cutoff {Cutoff:O} from window " +
            "{WindowText}; {CleanupCount} cleanups requested for {ReportCount} reports; {SkippedCount} reports " +
            "skipped because another cleanup already took them.",
            runId,
            stopwatch.ElapsedMilliseconds,
            cutoff,
            _settings.WindowText.SanitizeForLog(),
            outcome.CleanupCount,
            outcome.ReportCount,
            outcome.SkippedReportCount);
    }

    // Re-sends come first so an unanswered request is not left waiting behind a large new backlog. New reports
    // do not depend on them, so a re-send failure is logged rather than stopping every cleanup until it is fixed.
    private async Task ResendAsync(RetentionCheckRun run, Guid runId, CancellationToken cancellationToken)
    {
        try
        {
            await _resender.ResendAsync(run, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Re-sending unanswered retention requests failed for run {RunId}; new eligible reports are still " +
                "selected.",
                runId);
        }
    }
}
