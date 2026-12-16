using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;

// The request is well-formed but the task's current state does not allow it: a prerequisite is not
// Complete, the task completes through its own action rather than a save, or the evidence an action
// needs (a census pull, a report) is missing. ErrorCode is a stable, translatable key the UI shows;
// the message stays in English for logs.
public class OnboardingTaskStateException : Exception
{
    public OnboardingTaskStateException(string facilityId, OnboardingTaskKey task, string errorCode, string detail)
        : base(detail)
    {
        FacilityId = facilityId;
        Task = task;
        ErrorCode = errorCode;
    }

    public string FacilityId { get; }

    public OnboardingTaskKey Task { get; }

    public string ErrorCode { get; }
}
