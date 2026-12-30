namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// The English detail each OnboardingTaskStateException carries, one per state error code in
// OnboardingTaskErrorCodes. It is the exception's message, read in logs; the UI shows its own
// translated copy keyed by the code.
public static class OnboardingTaskStateDetails
{
    public const string TaskNotAvailable = "A prerequisite of this task is not complete.";
    public const string TaskNotEditable = "This task completes through its own action and has no values to save.";
    public const string TaskCompletesBySave = "This task completes through its own save, not a completion action.";
    public const string TaskNotStarted = "Save this task before running this action.";
    public const string ConnectionDetailsRequired = "Save a valid FHIR server base URL before testing the connection.";
    public const string CensusListsIncomplete = "Save all six valid list ids before pulling the census.";
    public const string SftpLocationIncomplete = "Save a valid SFTP host and port before validating the census files.";
    public const string CensusPullRequired = "Pull the census and find all six lists before reviewing the results.";
    public const string ReportRequired = "Generate a test report before completing this task.";
    public const string AccurateReportRequired = "Mark at least one report accurate before completing this task.";
    public const string FacilityNotRegistered = "Tenant has no record for this facility, so its FHIR configuration cannot be written.";
}
