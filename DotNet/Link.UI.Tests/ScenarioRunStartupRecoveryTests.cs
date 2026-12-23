using Automation.UI.Models;
using Automation.UI.Services;
using FluentAssertions;
using LantanaGroup.Automation.Generation;
using LantanaGroup.Link.Automation.Link.Helpers;
using LantanaGroup.Link.Automation.Link.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Link.UI.Tests;

public sealed class ScenarioRunStartupRecoveryTests
{
    [Fact]
    public async Task Lease_lookup_failure_defers_reconciliation_and_retries_without_cancelling_owned_or_new_runs()
    {
        var ownedRunId = Guid.NewGuid();
        var orphanRunId = Guid.NewGuid();
        var finishedBeforeRetryRunId = Guid.NewGuid();
        var newlyStartedRunId = Guid.NewGuid();

        var store = new StubSnapshotStore(
            [ownedRunId, orphanRunId, finishedBeforeRetryRunId]);
        var runManager = new StubRunManager(store);

        var attempts = 0;
        var retryCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deferral = new DelegateDeferral(_ =>
        {
            attempts++;
            if (attempts == 1)
                throw new InvalidOperationException("Mongo temporarily unavailable");

            // Before the retry reads active runs, one startup candidate finished cleanly
            // and this process started a brand-new run.
            store.MarkCompleted(finishedBeforeRetryRunId);
            store.AddActive(newlyStartedRunId);
            return Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid> { ownedRunId });
        });

        runManager.OnCancel = runId =>
        {
            if (runId == orphanRunId)
                retryCompleted.TrySetResult();
        };

        var services = new ServiceCollection()
            .AddSingleton<IScenarioStartupRecoveryDeferral>(deferral)
            .BuildServiceProvider();

        using var recovery = new ScenarioRunStartupRecoveryService(
            store,
            runManager,
            NullLogger<ScenarioRunStartupRecoveryService>.Instance,
            services,
            TimeSpan.FromMilliseconds(15));

        await recovery.StartAsync(CancellationToken.None);

        // Immediately after startup with a failed lease lookup, nothing should be cancelled or deleted.
        runManager.CancelledRuns.Should().BeEmpty();
        store.DeletedRuns.Should().BeEmpty();

        await retryCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await recovery.StopAsync(CancellationToken.None);

        runManager.CancelledRuns.Should().Equal(orphanRunId);
        store.DeletedRuns.Should().BeEmpty();
        attempts.Should().Be(2);
    }

    [Fact]
    public async Task StopAsync_cancels_deferred_retry_without_reconciling_when_leases_remain_unreadable()
    {
        var activeRunId = Guid.NewGuid();
        var store = new StubSnapshotStore([activeRunId]);
        var runManager = new StubRunManager(store);
        var deferral = new DelegateDeferral(_ => throw new InvalidOperationException("Lease store unreachable"));

        var services = new ServiceCollection()
            .AddSingleton<IScenarioStartupRecoveryDeferral>(deferral)
            .BuildServiceProvider();

        using var recovery = new ScenarioRunStartupRecoveryService(
            store,
            runManager,
            NullLogger<ScenarioRunStartupRecoveryService>.Instance,
            services,
            TimeSpan.FromSeconds(30));

        await recovery.StartAsync(CancellationToken.None);
        await recovery.StopAsync(CancellationToken.None);

        runManager.CancelledRuns.Should().BeEmpty();
        store.DeletedRuns.Should().BeEmpty();
    }

    private sealed class DelegateDeferral(Func<CancellationToken, Task<IReadOnlySet<Guid>>> handler)
        : IScenarioStartupRecoveryDeferral
    {
        public Task<IReadOnlySet<Guid>> RunIdsToDeferAsync(CancellationToken cancellationToken) =>
            handler(cancellationToken);
    }

    private sealed class StubSnapshotStore : ISnapshotStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<Guid, AutomationRunStatus> _runs = new();

        public StubSnapshotStore(IEnumerable<Guid> activeRunIds)
        {
            foreach (var id in activeRunIds)
                _runs[id] = AutomationRunStatus.Running;
        }

        public List<Guid> DeletedRuns { get; } = [];

        public void AddActive(Guid runId)
        {
            lock (_sync) _runs[runId] = AutomationRunStatus.Running;
        }

        public void MarkCompleted(Guid runId)
        {
            lock (_sync) _runs[runId] = AutomationRunStatus.Succeeded;
        }

        public void MarkCancelled(Guid runId)
        {
            lock (_sync) _runs[runId] = AutomationRunStatus.Cancelled;
        }

        public AutomationRunStatus? GetStatus(Guid runId)
        {
            lock (_sync) return _runs.TryGetValue(runId, out var status) ? status : null;
        }

        public Task<IReadOnlyList<RunSnapshotMeta>> GetActiveRunsAsync(CancellationToken ct = default)
        {
            lock (_sync)
            {
                IReadOnlyList<RunSnapshotMeta> list = _runs
                    .Where(kv => kv.Value is AutomationRunStatus.Queued or AutomationRunStatus.Running)
                    .Select(kv => new RunSnapshotMeta { RunId = kv.Key, IsActive = true })
                    .ToList();
                return Task.FromResult(list);
            }
        }

        public Task<IReadOnlyList<AutomationRunSummary>> GetAllRunSummariesAsync(DateTimeOffset? since = null, CancellationToken ct = default)
        {
            lock (_sync)
            {
                IReadOnlyList<AutomationRunSummary> list = _runs
                    .Select(kv => new AutomationRunSummary { RunId = kv.Key, Status = kv.Value })
                    .ToList();
                return Task.FromResult(list);
            }
        }

        public Task DeleteRunAsync(Guid runId, CancellationToken ct = default)
        {
            lock (_sync)
            {
                DeletedRuns.Add(runId);
                _runs.Remove(runId);
            }
            return Task.CompletedTask;
        }

        public Task DeleteRunAsync(Guid runId, bool retainOwnedFacilities, CancellationToken ct = default) =>
            DeleteRunAsync(runId, ct);

        public Task RegisterRunAsync(Guid runId, RunSnapshotMeta meta, CancellationToken ct = default) => throw new NotImplementedException();
        public Task UpdateRunMetaAsync(Guid runId, string facilityId, string reportId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task MarkAutomationCreatedFacilityAsync(AutomationRunSummary summary, string facilityId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task RetainOwnedFacilitiesAsync(AutomationRunSummary summary, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<RetainedFacility>> GetRetainedFacilitiesAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task ReleaseRetainedFacilityAsync(string facilityId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task MarkFacilityTeardownProgressAsync(Guid runId, string facilityId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<string>> GetFacilityTeardownProgressAsync(Guid runId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task ClearFacilityTeardownProgressAsync(Guid runId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task CompleteRunAsync(Guid runId, string? duration = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyCollection<string>> GetOngoingFacilityIdsAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<RunSnapshotMeta?> GetRunMetaAsync(Guid runId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task UpsertRunSummaryAsync(AutomationRunSummary summary, string? facilityId, string? reportId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task UpsertRunInputAsync(AutomationRunInputSnapshot input, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AutomationRunSummary?> GetRunSummaryAsync(Guid runId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AutomationRunInputSnapshot?> GetRunInputAsync(Guid runId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<PagedRunResult> GetRunsPageAsync(int pageNumber, int pageSize, string? sortBy = null, bool sortDescending = true, CancellationToken ct = default, DateTimeOffset? createdFromUtc = null, DateTimeOffset? createdBeforeUtc = null) => throw new NotImplementedException();
        public Task<IReadOnlyDictionary<Guid, ImportedBundleSnapshot>> GetImportedBundlesByIdsAsync(IEnumerable<Guid> bundleIds, CancellationToken ct = default) => throw new NotImplementedException();
        public Task SetDomainAsync<T>(Guid runId, string domain, T data, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<DomainSnapshot<T>?> GetDomainAsync<T>(Guid runId, string domain, CancellationToken ct = default) => throw new NotImplementedException();
        public Task AppendLogsAsync(Guid runId, IReadOnlyList<string> newLines, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<List<string>> GetLogsAsync(Guid runId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<RunLogPage> GetLogPageAsync(Guid runId, int pageNumber, int pageSize, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class StubRunManager(StubSnapshotStore store) : IAutomationRunManager
    {
        public List<Guid> CancelledRuns { get; } = [];
        public Action<Guid>? OnCancel { get; set; }

        public Task<bool> CancelRunAsync(Guid runId, CancellationToken cancellationToken = default)
        {
            CancelledRuns.Add(runId);
            store.MarkCancelled(runId);
            OnCancel?.Invoke(runId);
            return Task.FromResult(true);
        }

        public Task<AutomationRunSummary?> GetRunAsync(Guid runId, CancellationToken cancellationToken = default)
        {
            var status = store.GetStatus(runId);
            return Task.FromResult(status is null
                ? null
                : new AutomationRunSummary { RunId = runId, Status = status.Value });
        }

        public Task<Guid> StartAsync(StartScenarioRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AutomationRunIndexViewModel> GetRunsPageAsync(int pageNumber = 1, int pageSize = 20, string? sortBy = null, bool sortDescending = true, CancellationToken cancellationToken = default, DateTimeOffset? createdFromUtc = null, DateTimeOffset? createdBeforeUtc = null) => throw new NotImplementedException();
        public Task<AutomationRunSummary?> GetRunForDisplayAsync(Guid runId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> DeleteRunAsync(Guid runId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PipelineSummarySnapshotBuilder.PipelineSummarySnapshot?> GetPipelineSnapshotAsync(Guid runId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<GenerationManifestSnapshot?> GetGenerationManifestAsync(Guid runId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AbsUploadSnapshot?> GetAbsUploadSnapshotAsync(Guid runId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<RunDashboardStats> GetDashboardStatsAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PatientStateEvent> InjectAdmitAsync(Guid runId, string? patientId, string source, string? notes = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PatientStateEvent> InjectDischargeAsync(Guid runId, string patientId, string source, string? notes = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<LivePatientPoolEntry> GenerateLivePoolPatientAsync(Guid runId, string source, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<LivePatientPoolEntry> UploadLivePoolPatientAsync(Guid runId, string content, string? fileName, string source, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<LivePatientPoolEntry> ReferenceLivePoolPatientAsync(Guid runId, string patientId, string source, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<PatientStateEvent>> GetLiveEventsAsync(Guid runId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<LivePatientStateSnapshot> GetLivePatientStateAsync(Guid runId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}
