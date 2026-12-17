using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using Microsoft.Extensions.Logging.Abstractions;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// The v4 task graph: which tasks unlock which, and which are reset when a completed task changes.
//
// This is the only copy. The UI never receives these rules, only their results (OnboardingTaskState),
// so the dashboard cannot disagree with what the server enforces. Phase 1 kept the equivalent in the
// UI (flow.ts isComplete, gating.ts); that no longer works once a save must reset other tasks in the
// same transaction.
//
// Both maps are the prototype's, verbatim: Prerequisites from available(), Dependents from DEPS.
public static class OnboardingTaskGraph
{
    // v4 available(). Facility has no task prerequisite; it waits for an EHR vendor instead, which
    // lives in Tenant (mirrored on NhsnFacility) rather than in a task row. See IsAvailable.
    private static readonly Dictionary<OnboardingTaskKey, OnboardingTaskKey[]> Prerequisites = new()
    {
        [OnboardingTaskKey.Facility] = [],
        [OnboardingTaskKey.Server] = [OnboardingTaskKey.Facility],
        [OnboardingTaskKey.Hsloc] = [OnboardingTaskKey.Facility, OnboardingTaskKey.Server],
        [OnboardingTaskKey.Encounter] = [OnboardingTaskKey.Facility, OnboardingTaskKey.Server],
        [OnboardingTaskKey.Poi] = [OnboardingTaskKey.Facility, OnboardingTaskKey.Server],
        [OnboardingTaskKey.Identity] = [OnboardingTaskKey.Facility, OnboardingTaskKey.Server],
        [OnboardingTaskKey.Mrn] = [OnboardingTaskKey.Facility, OnboardingTaskKey.Server],
        [OnboardingTaskKey.Test] = [OnboardingTaskKey.Hsloc, OnboardingTaskKey.Encounter, OnboardingTaskKey.Poi, OnboardingTaskKey.Identity, OnboardingTaskKey.Mrn],
        [OnboardingTaskKey.Status] = [OnboardingTaskKey.Test]
    };

    // v4 DEPS. Test and Status have no entry: they complete through their own actions and nothing is
    // checked against them.
    //
    // Deliberately one level deep. Every task a change affects is already listed, so a reset never
    // triggers a further reset.
    private static readonly Dictionary<OnboardingTaskKey, OnboardingTaskKey[]> Dependents = new()
    {
        [OnboardingTaskKey.Facility] = [OnboardingTaskKey.Test, OnboardingTaskKey.Status],
        [OnboardingTaskKey.Server] = [OnboardingTaskKey.Poi, OnboardingTaskKey.Mrn, OnboardingTaskKey.Test, OnboardingTaskKey.Status],
        [OnboardingTaskKey.Hsloc] = [OnboardingTaskKey.Test, OnboardingTaskKey.Status],
        [OnboardingTaskKey.Encounter] = [OnboardingTaskKey.Test, OnboardingTaskKey.Status],
        [OnboardingTaskKey.Poi] = [OnboardingTaskKey.Mrn, OnboardingTaskKey.Test, OnboardingTaskKey.Status],
        [OnboardingTaskKey.Identity] = [OnboardingTaskKey.Test, OnboardingTaskKey.Status],
        [OnboardingTaskKey.Mrn] = [OnboardingTaskKey.Test, OnboardingTaskKey.Status]
    };

    // What a switch of EHR vendor invalidates. The vendor is not a task value (PUT /onboarding/vendor
    // sets it), so it has its own list: the census method depends on the vendor (patient lists or
    // SFTP), MRN samples can come from that census, and reports ran against the old setup. Phase 1
    // revoked the census and report sign-offs on a vendor change for the same reason.
    private static readonly OnboardingTaskKey[] VendorDependents =
        [OnboardingTaskKey.Poi, OnboardingTaskKey.Mrn, OnboardingTaskKey.Test, OnboardingTaskKey.Status];

    // Test and Status complete through their own actions (Generate Report, mark accurate), never
    // through PUT /onboarding/tasks/{task}.
    public static bool IsAutoSaved(OnboardingTaskKey task) => task is not (OnboardingTaskKey.Test or OnboardingTaskKey.Status);

    public static bool IsAvailable(OnboardingTaskKey task, IReadOnlySet<OnboardingTaskKey> complete, bool vendorSelected) =>
        task == OnboardingTaskKey.Facility ? vendorSelected : Prerequisites[task].All(complete.Contains);

    // Whether a change to `changed` can reset MRN Rules, so the caller only looks up MRN's sample
    // source when the answer can matter.
    public static bool CanReset(OnboardingTaskKey changed, OnboardingTaskKey dependent) =>
        Dependents.GetValueOrDefault(changed, []).Contains(dependent);

    // The tasks to reset after `changed`, which was Complete, is saved with different values. Only
    // dependents that are Complete are returned; unfinished tasks are left alone.
    //
    // MRN Rules is reset only when its sample patients come from the census configuration. If the
    // user uploaded patient IDs instead, the server and census lists don't affect it (v4 mrn.src).
    public static IReadOnlyList<OnboardingTaskKey> TasksToReset(
        OnboardingTaskKey changed,
        IReadOnlySet<OnboardingTaskKey> complete,
        bool mrnSamplesFromCensus) =>
        Dependents.GetValueOrDefault(changed, [])
            .Where(complete.Contains)
            .Where(task => task != OnboardingTaskKey.Mrn || mrnSamplesFromCensus)
            .ToList();

    // The tasks to reset after the EHR vendor is switched to a different one. Same rules as
    // TasksToReset: only Complete tasks, and MRN Rules only when its samples come from the census.
    public static IReadOnlyList<OnboardingTaskKey> TasksToResetForVendorChange(
        IReadOnlySet<OnboardingTaskKey> complete,
        bool mrnSamplesFromCensus) =>
        VendorDependents
            .Where(complete.Contains)
            .Where(task => task != OnboardingTaskKey.Mrn || mrnSamplesFromCensus)
            .ToList();

    // v4 status(): complete first, then not available, then started (a row exists), else ready. A
    // started task is Recheck when a change elsewhere reset it, NeedsAttention when its own evidence
    // failed or is out of date (OnboardingTaskEvidence.NeedsAttention), else InProgress.
    //
    // A Complete task stays Complete even if a prerequisite is later reopened. Pulling it back is the
    // job of TasksToReset at save time, as in the prototype, not of this read.
    public static IReadOnlyList<OnboardingTaskState> DeriveStatus(IEnumerable<OnboardingTask> rows, bool vendorSelected)
    {
        var byKey = rows.ToDictionary(row => row.TaskKey);
        var complete = CompleteTasks(byKey.Values);

        return Enum.GetValues<OnboardingTaskKey>()
            .Select(key =>
            {
                var row = byKey.GetValueOrDefault(key);

                var status =
                    complete.Contains(key) ? TaskDisplayStatus.Complete
                    : !IsAvailable(key, complete, vendorSelected) ? TaskDisplayStatus.NotAvailable
                    : row is null ? TaskDisplayStatus.Ready
                    : row.RecheckReason is not null ? TaskDisplayStatus.Recheck
                    : NeedsAttention(row) ? TaskDisplayStatus.NeedsAttention
                    : TaskDisplayStatus.InProgress;

                return new OnboardingTaskState { Key = key, Status = status, RecheckReason = row?.RecheckReason };
            })
            .ToList();
    }

    // Unreadable WorkflowJson reads as empty, so it never flags a task. It is not logged here: this
    // runs for every row on every task list read, and opening the task logs it once.
    private static bool NeedsAttention(OnboardingTask row) =>
        OnboardingTaskEvidence.NeedsAttention(
            OnboardingTaskWorkflowSerializer.Read(row.WorkflowJson, NullLogger.Instance, row.FacilityId, row.TaskKey),
            row.DataHash);

    public static IReadOnlySet<OnboardingTaskKey> CompleteTasks(IEnumerable<OnboardingTask> rows) =>
        rows.Where(row => row.Status == OnboardingTaskStatus.Complete)
            .Select(row => row.TaskKey)
            .ToHashSet();
}
