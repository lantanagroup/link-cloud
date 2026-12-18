using System.Text.Json;
using Automation.UI.Models;
using Automation.UI.Services;
using Automation.UI.Services.Persistence;
using LantanaGroup.Link.Automation.Link.Models;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Link.UI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Link.UI.Services.ReportBatches;

/// <summary>
/// Starts report runs up to the shared cap and keeps the rest queued.
/// The cap is the most runs in flight across open batches. A batch still will
/// not run more than the cap it started with. One run's failure does not stop
/// the others. One process owns an open batch while its lease is unexpired.
/// Startup recovery skips a live foreign lease and cancels in-flight work only
/// after that lease expires. A new process waits out a dead owner's lease, up
/// to <see cref="OwnerLease"/>. FHIR resource claims stay in this process.
/// Do not run two Link.UI replicas that both execute runs.
/// </summary>
public sealed class ReportBatchDispatcher : IHostedService
{
    public const string InterruptedByRestart = "Interrupted by process restart.";
    public const string CancelledBeforeStart = "Cancelled before start.";
    public const string InterruptedStart = "The start was interrupted before the run id was saved.";
    public const string LaunchNotFinished = "The launch was not finished.";
    public const string LaunchFailedBeforeDispatch = "The launch failed before it was dispatched.";

    /// <summary>How long another process waits before it may recover a batch this process stopped saving.</summary>
    public static readonly TimeSpan OwnerLease = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan LeaseRenewWithin = TimeSpan.FromSeconds(15);

    private readonly IReportBatchStore _batches;
    private readonly IReportBatchSettingsStore _settings;
    private readonly IScenarioStore _scenarios;
    private readonly IReportBatchEhrLookup _ehr;
    private readonly IReportBatchRunGateway _runs;
    private readonly TimeProvider _clock;
    private readonly ILogger<ReportBatchDispatcher> _logger;
    private readonly IServiceProvider? _services;
    private readonly string _ownerId = Guid.NewGuid().ToString("N");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private int _signaled;

    public ReportBatchDispatcher(
        IReportBatchStore batches,
        IReportBatchSettingsStore settings,
        IScenarioStore scenarios,
        IReportBatchEhrLookup ehr,
        IReportBatchRunGateway runs,
        TimeProvider clock,
        ILogger<ReportBatchDispatcher> logger,
        IServiceProvider? services = null)
    {
        _batches = batches;
        _settings = settings;
        _scenarios = scenarios;
        _ehr = ehr;
        _runs = runs;
        _clock = clock;
        _logger = logger;
        _services = services;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _batches.EnsureIndexesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Report batch indexes could not be ensured.");
        }

        try
        {
            await RecoverAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Report batch recovery failed. New batches can still start.");
        }

        _loop = Task.Run(() => LoopAsync(_stop.Token), CancellationToken.None);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stop.CancelAsync();
        if (_loop is null)
            return;

        try
        {
            await _loop.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The host stopped waiting. The loop ends on its own token.
        }
    }

    public async Task<ReportBatchDocument> StartBatchAsync(
        string? ehrSystem,
        IReadOnlyList<Guid>? scenarioIds,
        int? maxConcurrency,
        CancellationToken cancellationToken,
        Guid? launchId = null,
        AutomationRunInitiator? initiator = null)
    {
        var launchingUser = await ResolveLaunchInitiatorAsync(initiator, cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var batch = await CreateBatchAsync(
                ehrSystem,
                scenarioIds,
                maxConcurrency,
                launchId,
                launchingUser,
                cancellationToken);
            await _batches.InsertAsync(batch, cancellationToken);
            // The batch is saved. A disconnected caller must not cancel this start
            // or leave an attempt the next pass marks failed. Host shutdown still stops it.
            try
            {
                // The batch is saved. If dispatching it now fails, return it anyway so the
                // caller does not retry and create a duplicate. The dispatch loop picks it up.
                var peers = await ActivePeersAsync([batch], _stop.Token);
                await DispatchActiveAsync(peers, _stop.Token, [batch.BatchId]);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Report batch {BatchId} was saved, but dispatching it now failed.", batch.BatchId);
            }
            _logger.LogInformation(
                "Started report batch {BatchId} on {EhrSystem} with {RunCount} runs at cap {Cap}.",
                batch.BatchId,
                batch.EhrSystem.Sanitize(),
                batch.Items.Count,
                batch.MaxConcurrency);
            return batch;
        }
        finally
        {
            _gate.Release();
            Wake();
        }
    }

    /// <summary>
    /// Starts one batch per slice under one launch id. A later slice that fails
    /// cancels the batches already created for this launch.
    /// </summary>
    public async Task<ReportBatchLaunchStarted> StartLaunchAsync(
        IReadOnlyList<ReportBatchLaunchSlice>? slices,
        CancellationToken cancellationToken)
    {
        if (slices is null || slices.Count == 0)
            throw new InvalidOperationException("At least one EHR system is required.");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var slice in slices)
        {
            var name = _ehr.CanonicalName((slice.EhrSystem ?? string.Empty).Trim());
            if (name is null)
                throw new InvalidOperationException("ehrSystem is required and must be a configured EHR system.");
            if (!seen.Add(name))
                throw new InvalidOperationException($"{name} is selected more than once.");
        }

        var launchingUser = await ResolveLaunchInitiatorAsync(null, cancellationToken);
        var launchId = Guid.NewGuid();
        var created = new List<ReportBatchDocument>();
        try
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                foreach (var slice in slices)
                {
                    var batch = await CreateBatchAsync(
                        slice.EhrSystem,
                        slice.ScenarioIds,
                        slice.MaxConcurrency,
                        launchId,
                        launchingUser,
                        cancellationToken);
                    batch.LaunchSliceCount = slices.Count;
                    await _batches.InsertAsync(batch, cancellationToken);
                    created.Add(batch);
                }

                // All batches are saved. A disconnected caller must not cancel dispatch
                // or leave an attempt the next pass marks failed. Host shutdown still stops it.
                var peers = await ActivePeersAsync(created, _stop.Token);
                await DispatchActiveAsync(
                    peers,
                    _stop.Token,
                    created.Select(batch => batch.BatchId).ToHashSet());
            }
            catch (Exception)
            {
                // Still holding the gate. Mark the saved slices failed before the
                // gate is released, so the pump that wakes next does not start them.
                await MarkLaunchFailedAsync(launchId, created);
                throw;
            }
            finally
            {
                _gate.Release();
                Wake();
            }
        }
        catch (Exception ex)
        {
            var cancelError = await CancelCreatedAsync(await BatchesToCancelAsync(launchId, created));
            if (cancelError is not null)
            {
                throw new InvalidOperationException(
                    "The launch was not started. " + ex.Message
                    + " Cancelling the batches already created failed. " + cancelError,
                    ex);
            }

            throw;
        }

        _logger.LogInformation(
            "Started report launch {LaunchId} across {EhrCount} EHR systems.",
            launchId,
            created.Count);
        return new ReportBatchLaunchStarted(launchId, created);
    }

    public Task<ReportBatchDocument?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken)
        => _batches.GetAsync(batchId, cancellationToken);

    public async Task<ReportBatchDocument?> CancelBatchAsync(Guid batchId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var batch = await _batches.GetAsync(batchId, cancellationToken);
            if (batch is null)
                return null;

            if (!ReportBatchStatus.IsOpen(batch.Status))
                return batch;

            batch.CancelRequested = true;
            foreach (var item in batch.Items)
            {
                if (item.Status != ReportBatchItemStatus.Queued)
                    continue;

                item.Status = ReportBatchItemStatus.Cancelled;
                item.Error = CancelledBeforeStart;
            }

            if (LeaseHeldByOther(batch))
            {
                // Another process still owns this batch. Record the cancellation without
                // taking its lease, and leave cancelling its runs to that owner or to
                // recovery after the lease expires.
                Rollup(batch, _clock.GetUtcNow());
                await _batches.ReplaceAsync(batch, cancellationToken);
                return batch;
            }

            await SaveAsync(batch, cancellationToken);
            var peers = await ActivePeersAsync([batch], cancellationToken);
            await DispatchOneAsync(batch, peers, cancellationToken);
            return batch;
        }
        finally
        {
            _gate.Release();
            Wake();
        }
    }

    /// <summary>
    /// Cancels every still-open batch in the launch. One failure does not skip the others.
    /// </summary>
    public async Task<IReadOnlyList<ReportBatchDocument>> CancelLaunchAsync(
        Guid launchId,
        CancellationToken cancellationToken)
    {
        var batches = await _batches.ListByLaunchAsync(launchId, cancellationToken);
        var errors = new List<string>();
        foreach (var batch in batches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReportBatchStatus.IsOpen(batch.Status))
                continue;

            try
            {
                await CancelBatchAsync(batch.BatchId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "One or more EHR batches could not be cancelled. " + string.Join(" ", errors));
        }

        return await _batches.ListByLaunchAsync(launchId, cancellationToken);
    }

    public async Task RecoverAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var batches = await _batches.ListActiveAsync(cancellationToken);
            foreach (var batch in batches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (LeaseHeldByOther(batch))
                        continue;

                    await InterruptInFlightAsync(batch, cancellationToken);
                    await SaveAsync(batch, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Report batch {BatchId} could not be recovered.", batch.BatchId);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task PumpAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var batches = await _batches.ListActiveAsync(cancellationToken);
            await DispatchActiveAsync(batches, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<ReportBatchDocument>> BatchesToCancelAsync(
        Guid launchId,
        IReadOnlyList<ReportBatchDocument> created)
    {
        try
        {
            var stored = await _batches.ListByLaunchAsync(launchId, CancellationToken.None);
            if (stored.Count > 0)
                return stored;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not list launch {LaunchId} while undoing a failed start.", launchId);
        }

        return created;
    }

    private async Task MarkLaunchFailedAsync(Guid launchId, IReadOnlyList<ReportBatchDocument> created)
    {
        IReadOnlyList<ReportBatchDocument> saved;
        try
        {
            saved = await BatchesToCancelAsync(launchId, created);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not list launch {LaunchId} to mark it failed.", launchId);
            saved = created;
        }

        foreach (var batch in saved)
        {
            if (!ReportBatchStatus.IsOpen(batch.Status) || batch.LaunchFailed)
                continue;

            try
            {
                batch.LaunchFailed = true;
                await SaveAsync(batch, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not mark batch {BatchId} of a failed launch.", batch.BatchId);
            }
        }
    }

    /// <summary>
    /// Cancels the saved batches of a launch that was never finished: a later
    /// slice failed, or the process stopped before every slice was saved.
    /// </summary>
    private async Task CloseUnfinishedLaunchesAsync(
        IReadOnlyList<ReportBatchDocument> batches,
        CancellationToken cancellationToken)
    {
        var byLaunch = new Dictionary<Guid, List<ReportBatchDocument>>();
        foreach (var batch in batches)
        {
            if (batch.LaunchId is not Guid launchId || !ReportBatchStatus.IsOpen(batch.Status))
                continue;
            if (!byLaunch.TryGetValue(launchId, out var group))
                byLaunch[launchId] = group = [];
            group.Add(batch);
        }

        if (byLaunch.Count == 0)
            return;

        foreach (var (launchId, group) in byLaunch)
        {
            var expected = group.Max(batch => batch.LaunchSliceCount ?? 0);
            var failed = group.Any(batch => batch.LaunchFailed);
            if (!failed && (expected == 0 || group.Count >= expected))
                continue;

            // A closed slice is not in the active list. Count every stored slice.
            if (!failed)
            {
                var stored = await _batches.ListByLaunchAsync(launchId, cancellationToken);
                if (stored.Count >= expected)
                    continue;
            }

            var reason = failed ? LaunchFailedBeforeDispatch : LaunchNotFinished;
            foreach (var batch in group)
            {
                if (LeaseHeldByOther(batch))
                    continue;

                batch.CancelRequested = true;
                foreach (var item in batch.Items)
                {
                    if (item.Status != ReportBatchItemStatus.Queued)
                        continue;

                    item.Status = ReportBatchItemStatus.Cancelled;
                    item.Error = reason;
                }

                _logger.LogWarning(
                    "Report batch {BatchId} belongs to launch {LaunchId}, which was not finished. Cancelling it.",
                    batch.BatchId,
                    launchId);
            }
        }
    }

    private async Task<string?> CancelCreatedAsync(IReadOnlyList<ReportBatchDocument> created)
    {
        if (created.Count == 0)
            return null;

        var failures = new List<string>();
        foreach (var batch in created)
        {
            try
            {
                await CancelBatchAsync(batch.BatchId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                failures.Add(ex.Message);
            }
        }

        return failures.Count == 0 ? null : string.Join(" ", failures);
    }

    private async Task<ReportBatchDocument> CreateBatchAsync(
        string? ehrSystem,
        IReadOnlyList<Guid>? scenarioIds,
        int? maxConcurrency,
        Guid? launchId,
        AutomationRunInitiator? initiator,
        CancellationToken cancellationToken)
    {
        var ehr = _ehr.CanonicalName((ehrSystem ?? string.Empty).Trim());
        if (ehr is null)
            throw new InvalidOperationException("ehrSystem is required and must be a configured EHR system.");

        if (scenarioIds is null || scenarioIds.Count == 0)
            throw new InvalidOperationException("At least one scenario is required.");

        if (scenarioIds.Count > ReportBatchConcurrencyPolicy.MaxScenariosPerBatch)
        {
            throw new InvalidOperationException(
                $"A batch can include at most {ReportBatchConcurrencyPolicy.MaxScenariosPerBatch} scenarios.");
        }

        var savedCap = await _settings.GetMaxConcurrencyAsync(cancellationToken);
        var cap = ReportBatchConcurrencyPolicy.ResolveBatchCap(maxConcurrency, savedCap);
        var now = _clock.GetUtcNow();
        var items = new List<ReportBatchItemDocument>(scenarioIds.Count);
        var snapshots = new List<ReportBatchScenarioSnapshot>();
        var loaded = new Dictionary<Guid, TestScenarioDefinition>();
        for (var index = 0; index < scenarioIds.Count; index++)
        {
            var scenarioId = scenarioIds[index];
            if (scenarioId == Guid.Empty)
                throw new InvalidOperationException("scenarioId must be a UUID.");

            if (!loaded.TryGetValue(scenarioId, out var scenario))
            {
                scenario = await _scenarios.GetByIdAsync(scenarioId, cancellationToken);
                if (scenario is null)
                    throw new InvalidOperationException($"Scenario {scenarioId} was not found.");

                loaded[scenario.Id] = scenario;
                snapshots.Add(new ReportBatchScenarioSnapshot
                {
                    ScenarioId = scenario.Id,
                    DefinitionJson = StartScenarioRequest.DefinitionSnapshot(scenario)
                });
            }

            items.Add(new ReportBatchItemDocument
            {
                Ordinal = index,
                ScenarioId = scenario.Id,
                ScenarioName = scenario.Name,
                IsMetricsRun = scenario.IsMetricsRun,
                Status = ReportBatchItemStatus.Queued
            });
        }

        return new ReportBatchDocument
        {
            BatchId = Guid.NewGuid(),
            EhrSystem = ehr,
            LaunchId = launchId,
            InitiatorId = initiator?.Id,
            InitiatorName = initiator?.Name,
            MaxConcurrency = cap,
            Status = ReportBatchStatus.Queued,
            Items = items,
            ScenarioSnapshots = snapshots,
            CreatedAt = now
        };
    }

    private async Task DispatchActiveAsync(
        IReadOnlyList<ReportBatchDocument> batches,
        CancellationToken cancellationToken,
        HashSet<Guid>? propagateErrorBatchIds = null)
    {
        var savedFingerprints = new Dictionary<Guid, string>();
        var candidates = new List<ReportBatchDocument>();
        // Fingerprints from before unfinished launches are closed, so the close is saved.
        foreach (var batch in batches)
            savedFingerprints[batch.BatchId] = Fingerprint(batch);
        await CloseUnfinishedLaunchesAsync(batches, cancellationToken);

        foreach (var batch in batches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (LeaseHeldByOther(batch))
                {
                    // Leave the foreign lease alone. Saving it below would take ownership
                    // before the lease expires and skip restart interruption.
                    savedFingerprints.Remove(batch.BatchId);
                    continue;
                }

                if (ForeignOwnerExpired(batch))
                    await InterruptInFlightAsync(batch, cancellationToken);

                savedFingerprints.TryAdd(batch.BatchId, Fingerprint(batch));
                if (batch.CancelRequested)
                {
                    await CancelRunningAsync(batch, cancellationToken);
                }
                else
                {
                    foreach (var item in batch.Items.Where(row => row.Status == ReportBatchItemStatus.Running))
                        await ApplyObservedRunAsync(item, missingIsFailure: true, cancellationToken);

                    Rollup(batch, _clock.GetUtcNow());
                    if (ReportBatchStatus.IsOpen(batch.Status))
                        candidates.Add(batch);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                savedFingerprints.Remove(batch.BatchId);
                if (propagateErrorBatchIds?.Contains(batch.BatchId) == true)
                    throw;

                _logger.LogError(ex, "Report batch {BatchId} could not be dispatched.", batch.BatchId);
            }
        }

        // Allocate slots round-robin across waiting batches so a large queue on one EHR
        // does not starve another EHR before the shared concurrency ceiling is reached.
        var anyStarted = candidates.Count > 0;
        while (anyStarted)
        {
            anyStarted = false;
            for (var index = 0; index < candidates.Count; index++)
            {
                var batch = candidates[index];
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (await TryFillOneSlotAsync(batch, batches, cancellationToken))
                    {
                        savedFingerprints[batch.BatchId] = Fingerprint(batch);
                        anyStarted = true;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    savedFingerprints.Remove(batch.BatchId);
                    candidates.RemoveAt(index);
                    index--;
                    if (propagateErrorBatchIds?.Contains(batch.BatchId) == true)
                        throw;

                    _logger.LogError(ex, "Report batch {BatchId} could not be dispatched.", batch.BatchId);
                }
            }
        }

        foreach (var batch in batches)
        {
            if (!savedFingerprints.TryGetValue(batch.BatchId, out var before))
                continue;

            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(Fingerprint(batch), before, StringComparison.Ordinal) && LeaseIsFresh(batch))
                continue;

            try
            {
                await SaveAsync(batch, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (propagateErrorBatchIds?.Contains(batch.BatchId) == true)
                    throw;

                _logger.LogError(ex, "Report batch {BatchId} could not be dispatched.", batch.BatchId);
            }
        }
    }

    private async Task DispatchOneAsync(
        ReportBatchDocument batch,
        IReadOnlyList<ReportBatchDocument> peers,
        CancellationToken cancellationToken)
    {
        if (LeaseHeldByOther(batch))
            return;

        if (ForeignOwnerExpired(batch))
            await InterruptInFlightAsync(batch, cancellationToken);

        var before = Fingerprint(batch);
        if (batch.CancelRequested)
        {
            await CancelRunningAsync(batch, cancellationToken);
        }
        else
        {
            foreach (var item in batch.Items.Where(row => row.Status == ReportBatchItemStatus.Running))
                await ApplyObservedRunAsync(item, missingIsFailure: true, cancellationToken);

            while (await TryFillOneSlotAsync(batch, peers, cancellationToken))
                before = Fingerprint(batch);
        }

        if (string.Equals(Fingerprint(batch), before, StringComparison.Ordinal) && LeaseIsFresh(batch))
            return;

        await SaveAsync(batch, cancellationToken);
    }

    private async Task<bool> TryFillOneSlotAsync(
        ReportBatchDocument batch,
        IReadOnlyList<ReportBatchDocument> peers,
        CancellationToken cancellationToken)
    {
        var ceiling = GlobalCeiling(batch, peers);
        while (RunningCount(batch) < batch.MaxConcurrency && GlobalRunning(batch, peers) < ceiling)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var next = batch.Items
                .Where(row => row.Status == ReportBatchItemStatus.Queued)
                .OrderBy(row => row.Ordinal)
                .FirstOrDefault(row => !BlockedByOwnMetricsRun(batch, row));
            if (next is null)
                return false;

            if (!await TryStartAsync(batch, next, cancellationToken))
                continue;

            try
            {
                await SaveAsync(batch, cancellationToken);
            }
            catch (Exception ex)
            {
                // The run is already going. Keep it when cancellation is not confirmed
                // so the next pump reconciles that run instead of starting another.
                await AbandonUnsavedStartAsync(batch, next, ex);
                throw;
            }

            return true;
        }

        return false;
    }

    private async Task<bool> TryStartAsync(
        ReportBatchDocument batch,
        ReportBatchItemDocument item,
        CancellationToken cancellationToken)
    {
        var scenario = ScenarioFromSnapshot(batch, item.ScenarioId)
            ?? await _scenarios.GetByIdAsync(item.ScenarioId, cancellationToken);
        if (scenario is null)
        {
            item.Status = ReportBatchItemStatus.Failed;
            item.Error = $"Scenario {item.ScenarioId} was not found.";
            return false;
        }

        if (item.Status == ReportBatchItemStatus.Queued && item.RunId is null && item.StartAttemptId is not null)
        {
            item.Status = ReportBatchItemStatus.Failed;
            item.Error = InterruptedStart;
            item.StartAttemptId = null;
            return false;
        }

        var request = StartScenarioRequest.FromScenario(scenario);
        request.EhrSystem = batch.EhrSystem;
        item.StartAttemptId = Guid.NewGuid();
        try
        {
            await SaveAsync(batch, cancellationToken);
        }
        catch
        {
            item.StartAttemptId = null;
            throw;
        }

        try
        {
            item.RunId = await _runs.StartAsync(request, LaunchInitiator(batch), cancellationToken);
            item.Status = ReportBatchItemStatus.Running;
            item.Error = null;
            item.StartAttemptId = null;
            item.IsMetricsRun = scenario.IsMetricsRun;
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            item.StartAttemptId = null;
            item.Status = ReportBatchItemStatus.Failed;
            item.Error = ex.Message;
            _logger.LogWarning(
                ex,
                "Report batch {BatchId} did not start scenario {ScenarioId}. The other runs continue.",
                batch.BatchId,
                item.ScenarioId);
            return false;
        }
    }

    private async Task AbandonUnsavedStartAsync(
        ReportBatchDocument batch,
        ReportBatchItemDocument item,
        Exception saveError)
    {
        if (item.RunId is not Guid id)
        {
            item.StartAttemptId = null;
            return;
        }

        var cancelled = false;
        try
        {
            cancelled = await _runs.CancelRunAsync(id, CancellationToken.None);
        }
        catch (Exception cancelEx)
        {
            _logger.LogError(
                cancelEx,
                "Batch save failed after starting run {RunId}, and cancelling that run also failed.",
                id);
        }

        if (cancelled)
        {
            item.Status = ReportBatchItemStatus.Queued;
            item.RunId = null;
            item.Error = null;
            item.StartAttemptId = null;
            _logger.LogWarning(
                saveError,
                "Batch save failed after starting run {RunId}. The run was cancelled and the item stays queued.",
                id);
        }
        else
        {
            item.Status = ReportBatchItemStatus.Running;
            item.RunId = id;
            item.StartAttemptId = null;
            _logger.LogError(
                saveError,
                "Batch save failed after starting run {RunId}. Cancellation was not confirmed, so the item keeps that run.",
                id);
        }

        try
        {
            await SaveAsync(batch, CancellationToken.None);
        }
        catch (Exception retryEx)
        {
            _logger.LogError(
                retryEx,
                "Report batch {BatchId} could not record run {RunId} after the first save failed.",
                batch.BatchId,
                id);
        }
    }

    private async Task CancelRunningAsync(ReportBatchDocument batch, CancellationToken cancellationToken)
    {
        foreach (var item in batch.Items.Where(row => row.Status == ReportBatchItemStatus.Running))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.RunId is Guid runId)
            {
                try
                {
                    await _runs.CancelRunAsync(runId, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    item.Error = ex.Message;
                    _logger.LogWarning(
                        ex,
                        "Cancel failed for run {RunId} in batch {BatchId}. The other runs still cancel.",
                        runId,
                        batch.BatchId);
                }
            }

            await ApplyObservedRunAsync(item, missingIsFailure: false, cancellationToken);
        }
    }

    /// <summary>
    /// A run that was still going when the process stopped is not started again.
    /// Startup recovery cancels that run first and records "Cancelled by user
    /// (no active execution in this process)." The batch item still says it was
    /// interrupted by the restart. A run that already succeeded or failed keeps
    /// that result.
    /// </summary>
    private async Task InterruptInFlightAsync(ReportBatchDocument batch, CancellationToken cancellationToken)
    {
        foreach (var item in batch.Items)
        {
            if (item.Status != ReportBatchItemStatus.Running && item.RunId is null)
                continue;

            if (ReportBatchItemStatus.IsTerminal(item.Status))
                continue;

            AutomationRunSummary? summary = null;
            if (item.RunId is Guid runId)
                summary = await _runs.GetRunAsync(runId, cancellationToken);

            if (summary is { } finished && finished.Status.IsTerminal())
            {
                if (finished.Status == AutomationRunStatus.Cancelled)
                {
                    item.Status = ReportBatchItemStatus.Cancelled;
                    item.Error = InterruptedByRestart;
                    continue;
                }

                ApplyTerminal(item, finished);
                continue;
            }

            if (summary is not null && item.RunId is Guid runningId)
            {
                try
                {
                    await _runs.CancelRunAsync(runningId, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Restart recovery could not cancel run {RunId}.", runningId);
                }
            }

            item.Status = ReportBatchItemStatus.Cancelled;
            item.Error = InterruptedByRestart;
        }
    }

    private async Task ApplyObservedRunAsync(
        ReportBatchItemDocument item,
        bool missingIsFailure,
        CancellationToken cancellationToken)
    {
        if (item.RunId is not Guid runId)
        {
            item.Status = ReportBatchItemStatus.Failed;
            item.Error = "Running item has no run id.";
            return;
        }

        var summary = await _runs.GetRunAsync(runId, cancellationToken);
        if (summary is null)
        {
            item.Status = missingIsFailure ? ReportBatchItemStatus.Failed : ReportBatchItemStatus.Cancelled;
            item.Error ??= "Run was not found.";
            return;
        }

        if (!summary.Status.IsTerminal())
            return;

        ApplyTerminal(item, summary);
    }

    private static void ApplyTerminal(ReportBatchItemDocument item, AutomationRunSummary summary)
    {
        item.Status = summary.Status switch
        {
            AutomationRunStatus.Succeeded => ReportBatchItemStatus.Succeeded,
            AutomationRunStatus.Failed => ReportBatchItemStatus.Failed,
            AutomationRunStatus.Cancelled => ReportBatchItemStatus.Cancelled,
            _ => item.Status
        };
        item.Error = summary.Error;
    }

    private async Task<AutomationRunInitiator?> ResolveLaunchInitiatorAsync(
        AutomationRunInitiator? explicitInitiator,
        CancellationToken cancellationToken)
    {
        if (explicitInitiator is not null)
            return explicitInitiator;

        var users = _services?.GetService<IAdminBffUserService>();
        if (users is null)
            return null;

        try
        {
            return AutomationRunInitiator.FromUser(await users.GetCurrentUserAsync(cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(
                ex,
                "The signed-in user could not be read. The batch is recorded as started by the system.");
            return AutomationRunInitiator.System;
        }
    }

    private static AutomationRunInitiator? LaunchInitiator(ReportBatchDocument batch)
    {
        if (string.IsNullOrWhiteSpace(batch.InitiatorId))
            return null;

        return new AutomationRunInitiator(batch.InitiatorId, batch.InitiatorName);
    }

    private static TestScenarioDefinition? ScenarioFromSnapshot(ReportBatchDocument batch, Guid scenarioId)
    {
        var json = batch.ScenarioSnapshots?
            .FirstOrDefault(row => row.ScenarioId == scenarioId)
            ?.DefinitionJson;
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return StartScenarioRequest.ReadDefinitionSnapshot(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool BlockedByOwnMetricsRun(ReportBatchDocument batch, ReportBatchItemDocument item)
    {
        if (!item.IsMetricsRun)
            return false;

        return batch.Items.Any(other =>
            other.Ordinal != item.Ordinal
            && other.IsMetricsRun
            && other.Status == ReportBatchItemStatus.Running);
    }

    private async Task SaveAsync(ReportBatchDocument batch, CancellationToken cancellationToken)
    {
        Rollup(batch, _clock.GetUtcNow());
        StampLease(batch);
        await _batches.ReplaceAsync(batch, cancellationToken);
    }

    private async Task<List<ReportBatchDocument>> ActivePeersAsync(
        IReadOnlyList<ReportBatchDocument> current,
        CancellationToken cancellationToken)
    {
        var peers = (await _batches.ListActiveAsync(cancellationToken)).ToList();
        foreach (var batch in current)
        {
            var index = peers.FindIndex(peer => peer.BatchId == batch.BatchId);
            if (index >= 0)
                peers[index] = batch;
            else
                peers.Add(batch);
        }

        return peers;
    }

    private void StampLease(ReportBatchDocument batch)
    {
        if (!ReportBatchStatus.IsOpen(batch.Status))
        {
            batch.OwnerId = null;
            batch.OwnerLeaseUntil = null;
            return;
        }

        batch.OwnerId = _ownerId;
        batch.OwnerLeaseUntil = _clock.GetUtcNow().Add(OwnerLease);
    }

    private bool LeaseHeldByOther(ReportBatchDocument batch)
        => !string.IsNullOrEmpty(batch.OwnerId)
            && !string.Equals(batch.OwnerId, _ownerId, StringComparison.Ordinal)
            && batch.OwnerLeaseUntil > _clock.GetUtcNow();

    private bool ForeignOwnerExpired(ReportBatchDocument batch)
    {
        if (string.IsNullOrEmpty(batch.OwnerId)
            || string.Equals(batch.OwnerId, _ownerId, StringComparison.Ordinal))
        {
            return false;
        }

        return batch.OwnerLeaseUntil is not DateTimeOffset until || until <= _clock.GetUtcNow();
    }

    private bool LeaseIsFresh(ReportBatchDocument batch)
        => string.Equals(batch.OwnerId, _ownerId, StringComparison.Ordinal)
            && batch.OwnerLeaseUntil > _clock.GetUtcNow().Add(LeaseRenewWithin);

    private static int GlobalCeiling(ReportBatchDocument batch, IReadOnlyList<ReportBatchDocument> peers)
    {
        var ceiling = batch.MaxConcurrency;
        foreach (var peer in peers)
        {
            if (ReportBatchStatus.IsOpen(peer.Status) && peer.MaxConcurrency > ceiling)
                ceiling = peer.MaxConcurrency;
        }

        return ceiling;
    }

    private static int GlobalRunning(ReportBatchDocument batch, IReadOnlyList<ReportBatchDocument> peers)
    {
        var running = RunningCount(batch);
        foreach (var peer in peers)
        {
            if (peer.BatchId == batch.BatchId || !ReportBatchStatus.IsOpen(peer.Status))
                continue;
            running += RunningCount(peer);
        }

        return running;
    }

    private static string Fingerprint(ReportBatchDocument batch)
    {
        var text = new System.Text.StringBuilder();
        text.Append(batch.Status).Append('|').Append(batch.CancelRequested).Append('|');
        foreach (var item in batch.Items.OrderBy(row => row.Ordinal))
        {
            text.Append(item.Ordinal).Append(':')
                .Append(item.Status).Append(':')
                .Append(item.RunId).Append(':')
                .Append(item.StartAttemptId).Append(':')
                .Append(item.Error).Append(';');
        }

        return text.ToString();
    }

    private static void Rollup(ReportBatchDocument batch, DateTimeOffset now)
    {
        var anyOpen = batch.Items.Any(item => !ReportBatchItemStatus.IsTerminal(item.Status));
        if (batch.Items.Any(item => item.Status != ReportBatchItemStatus.Queued))
            batch.StartedAt ??= now;

        if (anyOpen)
        {
            batch.Status = batch.StartedAt is null ? ReportBatchStatus.Queued : ReportBatchStatus.Running;
            batch.FinishedAt = null;
            return;
        }

        batch.StartedAt ??= now;
        batch.FinishedAt ??= now;
        batch.Status = batch.CancelRequested ? ReportBatchStatus.Cancelled : ReportBatchStatus.Completed;
    }

    private static int RunningCount(ReportBatchDocument batch)
        => batch.Items.Count(item => item.Status == ReportBatchItemStatus.Running);

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await PumpAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Report batch dispatch failed.");
            }

            try
            {
                await _wake.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
                Interlocked.Exchange(ref _signaled, 0);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private void Wake()
    {
        if (Interlocked.Exchange(ref _signaled, 1) != 0)
            return;

        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            Interlocked.Exchange(ref _signaled, 1);
        }
    }
}
