namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;

// What OnboardingDrafts.DraftJson stores: the workflow-state fields of FacilityDraft, and nothing
// else. No configuration value may be added here — configuration belongs to the Link service that
// owns it and is read back on every GET /onboarding rather than persisted.
//
// The split runs per field, not per section, which is what makes this easy to get wrong. The UI's
// fhir slice carries fhirServerBaseUrl (Data Acquisition's) next to connectionTested (ours); its
// census slice carries sFTP settings (Data Acquisition's) next to accuracyAcknowledged (a BFF
// acknowledgement row) and sftpConnectionTested (ours). Only the "ours" fields appear below.
//
// Also absent, each owned elsewhere: currentStepId (the Facilities column), schemaVersion (its own
// column, read before this can be parsed), unlockedStepIds (its own column).
//
// The one slice that looks like an exception is LocationOrg, which keeps the rows under every
// resolution method. It is not one: Data Acquisition holds a single method's finished rows and has
// nowhere to put the others, so nothing else could keep them, and on read its answer still wins
// for the method it reports — what is stored here for that method is never shown in its place
// (see LocationOrgWorkflowState and LocationOrgDraftMerge).
//
// Mirrors NHSN-App-UI/src/core/onboarding/types.ts by hand — a field added there needs a matching
// change here.
public sealed record OnboardingDraftState
{
    // A drill-down inside a step. Today only Report Details uses one — it keeps its step's id so a
    // reload inside the drill-down returns there rather than to the top of the step.
    public StepView? CurrentView { get; init; }

    public FhirWorkflowState Fhir { get; init; } = new();

    public CensusWorkflowState Census { get; init; } = new();

    public EncounterWorkflowState Encounter { get; init; } = new();

    public ManualUploadWorkflowState ManualUpload { get; init; } = new();

    public ReportWorkflowState Report { get; init; } = new();

    public ReportResultsWorkflowState ReportResults { get; init; } = new();

    public ReportingPlanWorkflowState ReportingPlan { get; init; } = new();

    public LocationOrgWorkflowState LocationOrg { get; init; } = new();
}

public sealed record StepView
{
    public string StepId { get; init; } = string.Empty;
    public string View { get; init; } = string.Empty;
    public Dictionary<string, string>? Params { get; init; }
}

// Whether step 5's connection probe has been run. The FHIR settings themselves are Data
// Acquisition's.
public sealed record FhirWorkflowState
{
    public bool? ConnectionTested { get; init; }
}

// Whether the Cerner sFTP connection probe has been run. The sFTP settings themselves are Data
// Acquisition's.
public sealed record CensusWorkflowState
{
    public bool? SftpConnectionTested { get; init; }
}


public sealed record EncounterWorkflowState
{
    public List<string> CodeSystems { get; init; } = [];
}

public sealed record ManualUploadWorkflowState
{
    public string? UploadedFileName { get; init; }
    public DateTimeOffset? UploadedOn { get; init; }
}

// Report request state. measures, startDate and endDate are absent — those are Tenant's.
public sealed record ReportWorkflowState
{
    // Patient ids for an ad hoc request — a parameter the user is composing, not stored configuration.
    public List<string> PatientIds { get; init; } = [];

    public string? LastRequestedReportId { get; init; }
}

// Which report the user is looking at and its last seen status. accuracyAcknowledged is absent —
// acknowledgements are append-only BFF rows.
public sealed record ReportResultsWorkflowState
{
    public string? ViewingReportId { get; init; }
    public string? LatestStatus { get; init; }
}

public sealed record ReportingPlanWorkflowState
{
    public bool? Reviewed { get; init; }
}

// The Organization Identification step as the facility last left it: the method it had selected
// and the rows under every method, finished or not.
//
// This is the user's working copy, not configuration. Data Acquisition holds only the selected
// method's finished rows, as FHIRPath conditions, and stays the owner of those: on read its answer
// wins for the method it reports (see LocationOrgDraftMerge). What is kept here is everything it
// cannot hold - the rows parked under the other methods - so switching method does not cost the
// facility what it had already entered.
public sealed record LocationOrgWorkflowState
{
    public string? Method { get; init; }
    public List<string> ManagingOrganizationIds { get; init; } = [];
    public List<LocationTypeEntry> LocationTypes { get; init; } = [];
    public List<LocationIdentifierEntry> LocationIdentifiers { get; init; } = [];
    public string? CustomFhirPath { get; init; }
}
