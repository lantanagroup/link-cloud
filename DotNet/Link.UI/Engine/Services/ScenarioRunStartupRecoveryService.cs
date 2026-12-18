using LantanaGroup.Link.Automation.Link.Models;

namespace Automation.UI.Services;

/// <summary>
/// On host startup, reconciles any scenario runs that were still marked active.
/// Active runs are cancelled first; if cancellation cannot be applied, the run is hard deleted.
/// </summary>
public sealed class ScenarioRunStartupRecoveryService : IHostedService, IDisposable
{
    private static readonly TimeSpan DefaultLeaseRetryDelay = TimeSpan.FromSeconds(5);

    private readonly ISnapshotStore _snapshotStore;
    private readonly IAutomationRunManager _runManager;
    private readonly ILogger<ScenarioRunStartupRecoveryService> _logger;
    private readonly IServiceProvider _services;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _leaseRetryDelay;
    private readonly CancellationTokenSource _shutdownCts = new();
    private Task? _deferredRetryTask;

    public ScenarioRunStartupRecoveryService(
        ISnapshotStore snapshotStore,
        IAutomationRunManager runManager,
        ILogger<ScenarioRunStartupRecoveryService> logger,
        IServiceProvider services)
        : this(snapshotStore, runManager, logger, services, DefaultLeaseRetryDelay)
    {
    }

    internal ScenarioRunStartupRecoveryService(
        ISnapshotStore snapshotStore,
        IAutomationRunManager runManager,
        ILogger<ScenarioRunStartupRecoveryService> logger,
        IServiceProvider services,
        TimeSpan leaseRetryDelay)
    {
        _snapshotStore = snapshotStore;
        _runManager = runManager;
        _logger = logger;
        _services = services;
        _timeProvider = services.GetService<TimeProvider>() ?? TimeProvider.System;
        _leaseRetryDelay = leaseRetryDelay;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            var candidateRunIds = await GetCandidateRunIdsAsync(cancellationToken);
            if (candidateRunIds.Count == 0)
                return;

            // A batch whose owner lease has not expired may still be running in the
            // process that owns it. Leave its runs alone; batch recovery handles them
            // after the lease expires.
            var deferral = _services.GetService<IScenarioStartupRecoveryDeferral>();
            if (deferral is not null)
            {
                IReadOnlySet<Guid> deferred;
                try
                {
                    deferred = await deferral.RunIdsToDeferAsync(cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(
                        ex,
                        "Startup recovery could not read report batch leases. Deferring reconciliation of {Count} candidate run(s) and retrying in the background.",
                        candidateRunIds.Count);
                    _deferredRetryTask = RetryDeferredReconciliationAsync(
                        deferral,
                        candidateRunIds.ToHashSet(),
                        _shutdownCts.Token);
                    return;
                }

                FilterDeferred(candidateRunIds, deferred);
                if (candidateRunIds.Count == 0)
                    return;
            }

            await ReconcileAsync(candidateRunIds, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Startup recovery encountered an error while reconciling active scenario runs. Continuing startup.");
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _shutdownCts.CancelAsync();

        var retryTask = _deferredRetryTask;
        if (retryTask is null)
            return;

        try
        {
            await retryTask.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void Dispose()
    {
        _shutdownCts.Dispose();
    }

    private async Task RetryDeferredReconciliationAsync(
        IScenarioStartupRecoveryDeferral deferral,
        HashSet<Guid> originalCandidates,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_leaseRetryDelay, _timeProvider, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                var deferred = await deferral.RunIdsToDeferAsync(cancellationToken);
                var stillActive = await GetCandidateRunIdsAsync(cancellationToken);
                var candidates = stillActive
                    .Where(originalCandidates.Contains)
                    .ToList();

                FilterDeferred(candidates, deferred);
                if (candidates.Count > 0)
                    await ReconcileAsync(candidates, cancellationToken);

                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Deferred startup recovery still could not read report batch leases. Retrying in {DelaySeconds:0.#}s.",
                    _leaseRetryDelay.TotalSeconds);
            }
        }
    }

    private async Task<List<Guid>> GetCandidateRunIdsAsync(CancellationToken cancellationToken)
    {
        var activeRunMetas = await _snapshotStore.GetActiveRunsAsync(cancellationToken);
        var nonTerminalSummaries = await _snapshotStore.GetAllRunSummariesAsync(since: null, ct: cancellationToken)
            .ConfigureAwait(false);

        return activeRunMetas
            .Select(r => r.RunId)
            .Concat(nonTerminalSummaries
                .Where(r => r.Status is AutomationRunStatus.Queued or AutomationRunStatus.Running)
                .Select(r => r.RunId))
            .Distinct()
            .ToList();
    }

    private void FilterDeferred(List<Guid> candidateRunIds, IReadOnlySet<Guid> deferred)
    {
        var before = candidateRunIds.Count;
        candidateRunIds.RemoveAll(deferred.Contains);
        if (candidateRunIds.Count < before)
        {
            _logger.LogWarning(
                "Startup recovery left {Count} scenario run(s) alone because their report batch owner lease has not expired.",
                before - candidateRunIds.Count);
        }
    }

    private async Task ReconcileAsync(List<Guid> candidateRunIds, CancellationToken cancellationToken)
    {
        _logger.LogWarning("Startup recovery found {Count} non-terminal scenario run(s). Beginning cancel-or-delete reconciliation.", candidateRunIds.Count);

        var cancelledCount = 0;
        var deletedCount = 0;

        foreach (var runId in candidateRunIds)
        {
            try
            {
                var cancelled = await _runManager.CancelRunAsync(runId, cancellationToken);
                if (cancelled)
                {
                    var postCancel = await _runManager.GetRunAsync(runId, cancellationToken);
                    if (postCancel == null || postCancel.Status is not AutomationRunStatus.Queued and not AutomationRunStatus.Running)
                    {
                        cancelledCount++;
                        _logger.LogInformation("Startup recovery cancelled active scenario run {RunId}.", runId);
                        continue;
                    }

                    _logger.LogWarning(
                        "Startup recovery cancellation reported success for run {RunId}, but run remains active ({Status}). Hard deleting.",
                        runId,
                        postCancel.Status);
                }

                await _snapshotStore.DeleteRunAsync(runId, cancellationToken);
                deletedCount++;
                _logger.LogWarning("Startup recovery hard-deleted active scenario run {RunId} because cancellation was not possible.", runId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Startup recovery failed while reconciling run {RunId}. Attempting hard delete.", runId);

                try
                {
                    await _snapshotStore.DeleteRunAsync(runId, cancellationToken);
                    deletedCount++;
                    _logger.LogWarning("Startup recovery hard-deleted run {RunId} after cancellation error.", runId);
                }
                catch (Exception deleteEx)
                {
                    _logger.LogError(deleteEx, "Startup recovery could not hard-delete run {RunId}. Manual cleanup may be required.", runId);
                }
            }
        }

        _logger.LogWarning(
            "Startup recovery reconciliation complete. Candidates={Candidates}, Cancelled={Cancelled}, HardDeleted={Deleted}.",
            candidateRunIds.Count,
            cancelledCount,
            deletedCount);
    }
}
