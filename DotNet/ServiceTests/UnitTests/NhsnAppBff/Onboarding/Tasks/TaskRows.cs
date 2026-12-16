using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

// Builds the OnboardingTask rows the graph and save rules work on, so a test states only the facts
// it depends on.
internal static class TaskRows
{
    public const string FacilityId = "FAC-001";

    public static OnboardingTask Complete(OnboardingTaskKey key, string? dataHash = "H-" + nameof(Complete)) => new()
    {
        FacilityId = FacilityId,
        TaskKey = key,
        Status = OnboardingTaskStatus.Complete,
        DataHash = dataHash
    };

    public static OnboardingTask InProgress(OnboardingTaskKey key, string? dataHash = null, string? draftJson = "{}", OnboardingTaskKey? recheckReason = null) => new()
    {
        FacilityId = FacilityId,
        TaskKey = key,
        Status = OnboardingTaskStatus.InProgress,
        DataHash = dataHash,
        DraftJson = draftJson,
        RecheckReason = recheckReason
    };

    // Every task Complete: the state after the whole of onboarding has been finished once.
    public static List<OnboardingTask> AllComplete() =>
        Enum.GetValues<OnboardingTaskKey>().Select(key => Complete(key)).ToList();
}
