using System.Diagnostics;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Retention;

namespace LantanaGroup.Link.Report.Services;

/// <summary>
/// Starts the retention run an administrator asked for, unless another run is still in progress. See
/// dev-docs/retention-check.md.
/// </summary>
/// <remarks>
/// The lock is held for the whole run, so a second request cannot start between two batches when the services
/// have already answered the first one. It does not stop the scheduled check; if both run at once, each report
/// still goes to only one of them.
/// </remarks>
public class ManualRetentionRun : IManualRetentionRun
{
    private readonly RetentionCheckSettings _settings;
    private readonly IRetentionRunLock _runLock;
    private readonly IRetentionRunQuery _runQuery;
    private readonly IRetentionCleanupRequester _requester;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ManualRetentionRun> _logger;

    /// <summary>
    /// Creates the service.
    /// </summary>
    public ManualRetentionRun(RetentionCheckSettings settings,
                              IRetentionRunLock runLock,
                              IRetentionRunQuery runQuery,
                              IRetentionCleanupRequester requester,
                              IHostApplicationLifetime lifetime,
                              TimeProvider timeProvider,
                              ILogger<ManualRetentionRun> logger)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _runLock = runLock ?? throw new ArgumentNullException(nameof(runLock));
        _runQuery = runQuery ?? throw new ArgumentNullException(nameof(runQuery));
        _requester = requester ?? throw new ArgumentNullException(nameof(requester));
        _lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<ManualRetentionRunResult> RequestAsync(RetentionWindow? window,
                                                             string userId,
                                                             string userName,
                                                             CancellationToken cancellationToken)
    {
        if (!_settings.IsValid)
        {
            return new ManualRetentionRunResult
            {
                Status = ManualRetentionRunStatus.Failed,
                FailureReason = string.Join(" ", _settings.Errors)
            };
        }

        await using var heldLock = await _runLock.TryAcquireAsync(cancellationToken);
        var activeRun = await _runQuery.FindActiveAsync(cancellationToken);

        if (heldLock is null || activeRun is not null)
        {
            _logger.LogInformation("Refused a manual retention run because run {ActiveRunId} is still in progress.",
                                   activeRun?.RunId);

            return new ManualRetentionRunResult
            {
                Status = ManualRetentionRunStatus.Refused,
                ActiveRun = activeRun
            };
        }

        return await RunAsync(window ?? _settings.Window!, userId, userName, cancellationToken);
    }

    private async Task<ManualRetentionRunResult> RunAsync(RetentionWindow window,
                                                          string userId,
                                                          string userName,
                                                          CancellationToken cancellationToken)
    {
        using var activity = ServiceActivitySource.Instance?
            .StartActivity($"{nameof(ManualRetentionRun)}.Run");

        var stopwatch = Stopwatch.StartNew();
        var run = new RetentionRunRequest
        {
            RunId = Guid.NewGuid(),
            Window = window,
            CutoffDateTime = RetentionCutoff.From(_timeProvider.GetUtcNow(), window),
            InitiatedBy = RetentionInitiatedBy.Manual,
            InitiatedByUserId = userId,
            InitiatedByUserName = userName
        };
        activity?.SetTag("retention.run_id", run.RunId);
        activity?.SetTag("retention.cutoff", run.CutoffDateTime.ToString("O"));

        // A closed browser must not stop a batch between its record and its request, which nothing re-sends yet.
        var outcome = await _requester.RequestAsync(run, cancellationToken, _lifetime.ApplicationStopping);

        activity?.SetTag("retention.cleanups", outcome.CleanupCount);
        activity?.SetTag("retention.reports", outcome.ReportCount);

        _logger.LogInformation(
            "Manual retention run {RunId} finished requesting in {ElapsedMilliseconds} ms: cutoff {Cutoff:O} from " +
            "window {Window}; {CleanupCount} cleanups requested for {ReportCount} reports; {SkippedCount} reports " +
            "skipped because another cleanup already took them.",
            run.RunId,
            stopwatch.ElapsedMilliseconds,
            run.CutoffDateTime,
            RetentionWindowParser.Format(window),
            outcome.CleanupCount,
            outcome.ReportCount,
            outcome.SkippedReportCount);

        return new ManualRetentionRunResult
        {
            Status = StatusOf(outcome),
            Run = run,
            Outcome = outcome,
            FailureReason = outcome.CleanupCount == 0 ? outcome.StoppedReason : null
        };
    }

    private static ManualRetentionRunStatus StatusOf(RetentionRunOutcome outcome)
    {
        if (outcome.CleanupCount > 0)
        {
            return ManualRetentionRunStatus.Started;
        }

        return outcome.StoppedReason is null
            ? ManualRetentionRunStatus.NothingEligible
            : ManualRetentionRunStatus.Failed;
    }
}
