namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

// What OnboardingTask stores for a task.
//
// Only these two are stored. Not Available, Ready, Re-check needed and Needs attention are derived on every read by
// OnboardingTaskGraph.DeriveStatus, so they can never go stale against the rows they come from.
public enum OnboardingTaskStatus
{
    InProgress,
    Complete
}
