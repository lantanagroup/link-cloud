using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;

// Another tab or person saved this task since the caller last read it: the If-Match RowVersion no
// longer matches, or was missing for a row that exists. Nothing was saved and Link was not called.
public class OnboardingTaskConcurrencyException : Exception
{
    public OnboardingTaskConcurrencyException(string facilityId, OnboardingTaskKey task)
        : base($"The {task} task for facility {facilityId} was changed by another save.")
    {
        FacilityId = facilityId;
        Task = task;
    }

    public string FacilityId { get; }

    public OnboardingTaskKey Task { get; }
}
