using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;

// One onboarding task for one facility. One row per facility and task, created the first time the
// task is saved; a task with no row is Ready (or Not Available).
//
// Configuration lives here only while it is incomplete. Once a save finds the task complete, the
// values are written to the Link service that owns them and DraftJson is cleared - from then on the
// values are read back from Link, as in Phase 1. Secrets never enter DraftJson.
//
// See OnboardingTaskSave for how each save changes the row, and OnboardingTaskGraph for which tasks
// a change resets. Mapped in OnboardingTaskConfiguration.
public class OnboardingTask
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string FacilityId { get; set; } = string.Empty;

    public OnboardingTaskKey TaskKey { get; set; }

    public OnboardingTaskStatus Status { get; set; }

    // The task whose change reset this one. Set only on a task pulled back from Complete, and
    // cleared when it is completed again. Drives "Re-check needed: Server Connection changed".
    public OnboardingTaskKey? RecheckReason { get; set; }

    // Schema version of DraftJson and WorkflowJson, so an older row can be migrated on read rather
    // than failing to deserialize - the same pattern as OnboardingDraft.
    public int SchemaVersion { get; set; }

    // The task's values while they are incomplete. Null once the task is complete, because Link
    // then holds them; it stays null through a re-check reset, because Link still does.
    public string? DraftJson { get; set; }

    // BFF-held values that Link has no field for (the IT-authentication tick, the reporting-plan
    // acknowledgement, the multi-facility answer) and the evidence the task was checked against its
    // values (connection test, census pull and review). Each piece of evidence carries the DataHash
    // it ran against and counts only while that still matches. See OnboardingTaskWorkflow.
    public string WorkflowJson { get; set; } = "{}";

    // Fingerprint of the task's configuration values as last saved, after trimming and sorting.
    // With DraftJson null it is the fingerprint of what Link holds.
    public string? DataHash { get; set; }

    public DateTime UpdatedOn { get; set; } = DateTime.UtcNow;

    public string? UpdatedBy { get; set; }

    // Unlike OnboardingDraft, a lost race here costs a task's values, so a save takes If-Match.
    public byte[] RowVersion { get; set; } = [];
}
