namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

// The status the dashboard, sub-nav and help drawer show for a task. Derived on every read by
// OnboardingTaskGraph.DeriveStatus from the stored OnboardingTaskStatus, the re-check reason and the
// task's evidence; never stored. The UI declares a matching union, so never rename or reorder
// members; add new ones at the end.
//
// NeedsAttention: an unfinished task whose check (connection test, census pull or review) failed or
// ran against values that have since changed.
public enum TaskDisplayStatus
{
    NotAvailable,
    Ready,
    InProgress,
    Recheck,
    Complete,
    NeedsAttention
}
