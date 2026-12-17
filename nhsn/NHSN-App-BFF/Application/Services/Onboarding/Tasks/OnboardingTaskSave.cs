using System.Security.Cryptography;
using System.Text;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// The row-level rules of a task save (PUT /onboarding/tasks/{task}), kept apart from the Link writes
// so the whole state machine reads in one place and every rule is a unit test without a database.
//
// It has two halves because the Link write sits between them: Plan decides what happens, the caller
// writes to Link if the plan says so, and only then does Apply change the rows. A failed Link write
// therefore leaves every row as it was.
//
// An Invalid save never reaches here: it is refused with 422 before Plan, and nothing changes.
public static class OnboardingTaskSave
{
    // Version of DraftJson and WorkflowJson. Bump when a change is not readable by the previous
    // shape, and migrate on read, as DraftSchema does for OnboardingDrafts.
    public const int CurrentSchemaVersion = 1;

    // SHA-256 of the task's values after that task's handler has trimmed and sorted them. Equal
    // values always give an equal hash, which is what makes a retried save harmless.
    public static string ComputeHash(string canonicalValuesJson) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalValuesJson)));

    public static TaskSavePlan Plan(
        OnboardingTask row,
        IEnumerable<OnboardingTask> facilityRows,
        bool isComplete,
        string dataHash,
        bool mrnSamplesFromCensus)
    {
        var wasComplete = row.Status == OnboardingTaskStatus.Complete;
        var valuesChanged = row.DataHash != dataHash;

        // Link already holds exactly these values when there is no draft and the hash is unchanged:
        // a save with no edits, or confirming a task that was reset for re-check. A new row has a
        // null DataHash, so it never matches.
        var linkHoldsValues = row.DraftJson is null && row.DataHash is not null && !valuesChanged;

        // Only a change to a completed task resets anything. A task that was In Progress cannot have
        // had anything checked against it, and a retry of the same values hashes the same.
        IReadOnlyList<OnboardingTaskKey> resetTasks = wasComplete && valuesChanged
            ? OnboardingTaskGraph.TasksToReset(
                row.TaskKey,
                OnboardingTaskGraph.CompleteTasks(facilityRows),
                mrnSamplesFromCensus)
            : [];

        return new TaskSavePlan(isComplete, dataHash, WriteToLink: isComplete && !linkHoldsValues, resetTasks);
    }

    public static void Apply(
        TaskSavePlan plan,
        OnboardingTask row,
        IEnumerable<OnboardingTask> facilityRows,
        string draftJson,
        string workflowJson,
        string? updatedBy,
        DateTime now)
    {
        row.Status = plan.IsComplete ? OnboardingTaskStatus.Complete : OnboardingTaskStatus.InProgress;

        // Complete values now live in Link; an incomplete set waits here until it is complete.
        row.DraftJson = plan.IsComplete ? null : draftJson;
        row.DataHash = plan.DataHash;
        row.WorkflowJson = workflowJson;
        row.SchemaVersion = CurrentSchemaVersion;

        // "Re-check needed" stays until the task is actually completed again.
        if (plan.IsComplete)
        {
            row.RecheckReason = null;
        }

        row.UpdatedOn = now;
        row.UpdatedBy = updatedBy;

        foreach (var dependent in facilityRows.Where(r => plan.ResetTasks.Contains(r.TaskKey)))
        {
            Reset(dependent, row.TaskKey, updatedBy, now);
        }
    }

    // A reset with no task save behind it: the EHR vendor was switched (PUT /onboarding/vendor). The
    // reason shown is Facility Details, where the vendor is shown and changed.
    public static void ResetForVendorChange(
        IEnumerable<OnboardingTask> facilityRows,
        IReadOnlyList<OnboardingTaskKey> resetTasks,
        string? updatedBy,
        DateTime now)
    {
        foreach (var dependent in facilityRows.Where(r => resetTasks.Contains(r.TaskKey)))
        {
            Reset(dependent, OnboardingTaskKey.Facility, updatedBy, now);
        }
    }

    // Pulls a Complete task back for re-check. Its Link configuration is left exactly as it is: the
    // user re-confirms it by saving the task again.
    private static void Reset(OnboardingTask dependent, OnboardingTaskKey reason, string? updatedBy, DateTime now)
    {
        dependent.Status = OnboardingTaskStatus.InProgress;
        dependent.RecheckReason = reason;

        // Its census pull and reviewer answer were checked against the old values. Poi holds no other
        // workflow fields, so the whole document goes.
        if (dependent.TaskKey == OnboardingTaskKey.Poi)
        {
            dependent.WorkflowJson = OnboardingTaskWorkflowSerializer.Write(OnboardingTaskWorkflow.Empty);
        }

        dependent.UpdatedOn = now;
        dependent.UpdatedBy = updatedBy;
    }
}

public sealed record TaskSavePlan(
    bool IsComplete,
    string DataHash,
    bool WriteToLink,
    IReadOnlyList<OnboardingTaskKey> ResetTasks);
