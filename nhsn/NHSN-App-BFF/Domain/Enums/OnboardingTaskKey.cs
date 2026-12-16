namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

// The nine Phase 2 onboarding tasks, as the v4 dashboard shows them.
//
// Stored by name in OnboardingTask.TaskKey and OnboardingTask.RecheckReason, and sent to the UI by
// name, so renaming or reordering a member is a data migration and a UI contract break.
public enum OnboardingTaskKey
{
    // Step 1, completed in order.
    Facility,
    Server,

    // Step 2, completed in any order.
    Hsloc,
    Encounter,
    Poi,
    Identity,
    Mrn,

    // Step 3, completed in order. Neither is auto-saved: Test completes when a report is
    // generated, Status when a report is marked accurate.
    Test,
    Status
}
