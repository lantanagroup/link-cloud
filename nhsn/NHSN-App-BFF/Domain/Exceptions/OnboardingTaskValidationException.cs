using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;

// A task save carried a value in a bad format (a malformed URL, a duplicate row, a value out of
// range). Nothing was saved. Errors are keyed by the camelCase field path and hold stable error
// codes the UI translates (onboarding:tasks.errors.<code>), never sentences.
public class OnboardingTaskValidationException : Exception
{
    public OnboardingTaskValidationException(OnboardingTaskKey task, IReadOnlyDictionary<string, string[]> errors)
        : base($"The {task} task values are invalid.")
    {
        Task = task;
        Errors = errors;
    }

    public OnboardingTaskKey Task { get; }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}
