namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// Stable, translatable codes the onboarding task routes send in place of sentences. The UI
// translates them as onboarding:tasks.errors.<code>; the BFF's Localization/*/onboarding.json
// carries the same keys. Never rename a value - cached UI bundles look them up by name.
public static class OnboardingTaskErrorCodes
{
    // Field errors (422): a value in a bad format. Keyed by field path in the ValidationProblem.
    public const string InvalidFormat = "invalidFormat";
    public const string InvalidUrl = "invalidUrl";
    public const string OutOfRange = "outOfRange";
    public const string InvalidTime = "invalidTime";
    public const string PullTimeOrder = "pullTimeOrder";
    public const string InvalidDuration = "invalidDuration";
    public const string InvalidFhirId = "invalidFhirId";
    public const string InvalidFhirPath = "invalidFhirPath";
    public const string InvalidOption = "invalidOption";
    public const string DuplicateRow = "duplicateRow";
    public const string ContradictoryRule = "contradictoryRule";
    public const string TooLong = "tooLong";
    public const string TooManyRows = "tooManyRows";

    // State errors (409): the request is well-formed but the task's state doesn't allow it.
    public const string TaskNotAvailable = "taskNotAvailable";
    public const string TaskNotEditable = "taskNotEditable";
    public const string TaskCompletesBySave = "taskCompletesBySave";
    public const string TaskNotStarted = "taskNotStarted";
    public const string ConnectionDetailsRequired = "connectionDetailsRequired";
    public const string CensusListsIncomplete = "censusListsIncomplete";
    public const string SftpLocationIncomplete = "sftpLocationIncomplete";
    public const string CensusPullRequired = "censusPullRequired";
    public const string ReportRequired = "reportRequired";
    public const string AccurateReportRequired = "accurateReportRequired";
    public const string FacilityNotRegistered = "facilityNotRegistered";

    // Not found (404): the {task} route value names no onboarding task.
    public const string UnknownTask = "unknownTask";

    #region Request fields

    public const string AnswerField = "answer";
    public const string VendorField = "vendor";
    public const string UsernameField = "username";
    public const string PasswordField = "password";

    #endregion
}
