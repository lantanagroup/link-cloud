namespace LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Errors;

// The ProblemDetails text the onboarding task handlers send. Short, user-safe English; the UI shows
// its own translated copy keyed by status and errorCode, so these are the fallback a consumer that
// doesn't recognize the code (logs, Swagger) reads.
public static class OnboardingTaskProblemText
{
    // The ProblemDetails extension carrying a stable, translatable code. Same name as
    // InvalidFhirConfigurationExceptionHandler's, which the UI's HttpError.errorCode already reads.
    public const string ErrorCodeExtension = "errorCode";

    public const string InvalidValuesTitle = "Some values are not in a valid format.";
    public const string InvalidValuesDetail = "Nothing was saved. Correct the highlighted fields and the task saves again.";

    public const string ConflictTitle = "This task was changed in another tab or by another person.";
    public const string ConflictDetail = "Nothing was saved. Reload the task to see the latest values.";

    public const string StateTitle = "This action isn't available for the task right now.";

    public const string UnknownTaskTitle = "There's no onboarding task with that name.";

    public const string AdminRequiredTitle = "You don't have permission to change this facility's onboarding.";
    public const string AdminRequiredDetail = "Facility administrator access is required.";
}
