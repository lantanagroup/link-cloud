using System.Text.Json;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// The document in OnboardingTask.WorkflowJson: values that stay in the BFF because Link has no
// field for them, and the evidence a task was checked against.
//
// One flat shape for every task rather than one per task: each field belongs to exactly one task and
// the rest stay null and are omitted when written, so a row holds only its own fields.
public sealed record OnboardingTaskWorkflow
{
    public static readonly OnboardingTaskWorkflow Empty = new();

    // Facility Details.
    public bool? ReportingPlanAcknowledged { get; init; }

    // Set Up Server Connection.
    public bool? AuthAcknowledged { get; init; }
    public ConnectionTestEvidence? ConnectionTest { get; init; }

    // Map Encounter Codes. Phase 1 kept this list in the draft too; Normalization has no field for it.
    public IReadOnlyList<string>? EncounterCodeSystems { get; init; }

    // Configure Patient of Interest List.
    public CensusPullEvidence? CensusPull { get; init; }
    public CensusReviewEvidence? CensusReview { get; init; }

    // Confirm Facility's Identity.
    public bool? HasMultipleFacilities { get; init; }
}

public sealed record ConnectionTestEvidence
{
    public required bool Success { get; init; }
    public string? Detail { get; init; }
    public string? Url { get; init; }
    public required string DataHash { get; init; }
    public required DateTime TestedOn { get; init; }
}

public sealed record CensusPullEvidence
{
    public required bool AllListsFound { get; init; }
    public string? FailedListKey { get; init; }
    public required string DataHash { get; init; }
    public required DateTime PulledOn { get; init; }

    public int? FileCount { get; init; }
    public int? PatientCount { get; init; }
    public string? UsernameHash { get; init; }
}

public sealed record CensusReviewEvidence
{
    public required CensusReviewAnswer Answer { get; init; }
    public required string DataHash { get; init; }
    public required DateTime ReviewedOn { get; init; }
}

public static class OnboardingTaskWorkflowSerializer
{
    // Malformed JSON reads as empty rather than throwing: losing a stored tick or a stale piece of
    // evidence only means the user re-confirms it, while throwing would lock the task.
    public static OnboardingTaskWorkflow Read(string? json, ILogger logger, string facilityId, OnboardingTaskKey task)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return OnboardingTaskWorkflow.Empty;
        }

        try
        {
            return JsonSerializer.Deserialize<OnboardingTaskWorkflow>(json, OnboardingTaskJson.Options) ?? OnboardingTaskWorkflow.Empty;
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Unreadable WorkflowJson for task {Task} of facility {FacilityId}; treating it as empty.", task, facilityId);
            return OnboardingTaskWorkflow.Empty;
        }
    }

    public static string Write(OnboardingTaskWorkflow workflow) =>
        JsonSerializer.Serialize(workflow, OnboardingTaskJson.Options);
}

// Whether a task's evidence still holds for the values being saved. Each check stores the DataHash
// it ran against and counts only while that still matches - the server-side form of the prototype's
// "Changed since last validation, validate again".
public static class OnboardingTaskEvidence
{
    public static bool IsCurrent(OnboardingTaskKey task, OnboardingTaskWorkflow workflow, string dataHash) => task switch
    {
        OnboardingTaskKey.Server => IsConnectionTestCurrent(workflow, dataHash),
        OnboardingTaskKey.Poi => IsCensusPullCurrent(workflow, dataHash) && IsCensusReviewValid(workflow, dataHash),
        _ => true
    };

    public static bool IsConnectionTestCurrent(OnboardingTaskWorkflow workflow, string? dataHash) =>
        workflow.ConnectionTest is { Success: true } test && test.DataHash == dataHash;

    public static bool IsCensusPullCurrent(OnboardingTaskWorkflow workflow, string? dataHash) =>
        workflow.CensusPull is { AllListsFound: true } pull && pull.DataHash == dataHash;

    public static bool IsPullForUsername(CensusPullEvidence pull, string? usernameHash) =>
        pull.UsernameHash is null || string.Equals(pull.UsernameHash, usernameHash, StringComparison.OrdinalIgnoreCase);

    public static bool IsCensusReviewValid(OnboardingTaskWorkflow workflow, string? dataHash) =>
        workflow.CensusReview is { Answer: CensusReviewAnswer.Valid } review && review.DataHash == dataHash;

    // Whether a check the user ran failed or no longer matches the saved values: the prototype's
    // "Needs attention". A check never run is not a failure, and a census review waiting for an
    // approver is pending rather than failed. Each workflow field belongs to one task, so no task
    // switch is needed.
    public static bool NeedsAttention(OnboardingTaskWorkflow workflow, string? dataHash) =>
        (workflow.ConnectionTest is { } test && (!test.Success || test.DataHash != dataHash)) ||
        (workflow.CensusPull is { } pull && (!pull.AllListsFound || pull.DataHash != dataHash)) ||
        (workflow.CensusReview is { } review && (review.Answer == CensusReviewAnswer.DoesNotMatch || review.DataHash != dataHash));

    public static TaskEvidence Summarize(OnboardingTaskWorkflow workflow, string? dataHash) => new()
    {
        ConnectionTest = workflow.ConnectionTest is { } test
            ? new ConnectionTestSummary { Success = test.Success, Detail = test.Detail, TestedOn = test.TestedOn, IsCurrent = test.DataHash == dataHash }
            : null,
        CensusPull = workflow.CensusPull is { } pull
            ? new CensusPullSummary
            {
                AllListsFound = pull.AllListsFound,
                FailedListKey = pull.FailedListKey,
                FileCount = pull.FileCount,
                PatientCount = pull.PatientCount,
                PulledOn = pull.PulledOn,
                IsCurrent = pull.DataHash == dataHash
            }
            : null,
        CensusReview = workflow.CensusReview is { } review
            ? new CensusReviewSummary { Answer = review.Answer, ReviewedOn = review.ReviewedOn, IsCurrent = review.DataHash == dataHash }
            : null
    };
}
