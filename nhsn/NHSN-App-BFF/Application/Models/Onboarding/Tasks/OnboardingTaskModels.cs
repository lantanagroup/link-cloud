using System.Text.Json;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;

public sealed record OnboardingTaskState
{
    public required OnboardingTaskKey Key { get; init; }
    public required TaskDisplayStatus Status { get; init; }

    public OnboardingTaskKey? RecheckReason { get; init; }
}

public sealed record OnboardingTasksResponse
{
    public required IReadOnlyList<OnboardingTaskState> Tasks { get; init; }
}

public sealed record TaskSaved
{
    public required string RowVersion { get; init; }
    public string? DataHash { get; init; }
    public required IReadOnlyList<OnboardingTaskState> Tasks { get; init; }
}

public sealed record OnboardingTaskDetail
{
    public required OnboardingTaskKey Key { get; init; }
    public required TaskDisplayStatus Status { get; init; }
    public OnboardingTaskKey? RecheckReason { get; init; }

    public string? RowVersion { get; init; }
    public string? DataHash { get; init; }
    public JsonElement? Values { get; init; }

    public required TaskEvidence Evidence { get; init; }
}

public sealed record OnboardingTaskDetailsResponse
{
    public required IReadOnlyList<OnboardingTaskDetail> Tasks { get; init; }
}

public sealed record TaskEvidence
{
    public ConnectionTestSummary? ConnectionTest { get; init; }
    public CensusPullSummary? CensusPull { get; init; }
    public CensusReviewSummary? CensusReview { get; init; }
}

public sealed record ConnectionTestSummary
{
    public required bool Success { get; init; }
    public string? Detail { get; init; }
    public required DateTime TestedOn { get; init; }
    public required bool IsCurrent { get; init; }
}

public sealed record CensusPullSummary
{
    public required bool AllListsFound { get; init; }
    public string? FailedListKey { get; init; }
    public int? FileCount { get; init; }
    public int? PatientCount { get; init; }
    public required DateTime PulledOn { get; init; }
    public required bool IsCurrent { get; init; }
}

public sealed record CensusReviewSummary
{
    public required CensusReviewAnswer Answer { get; init; }
    public required DateTime ReviewedOn { get; init; }
    public required bool IsCurrent { get; init; }
}

public sealed record ConnectionTestResponse
{
    public required string RowVersion { get; init; }
    public string? DataHash { get; init; }
    public required IReadOnlyList<OnboardingTaskState> Tasks { get; init; }
    public required ConnectionResult Result { get; init; }
}

public sealed record CensusPullResponse
{
    public required string RowVersion { get; init; }
    public string? DataHash { get; init; }
    public required IReadOnlyList<OnboardingTaskState> Tasks { get; init; }
    public required bool AllListsFound { get; init; }
    public string? FailedListKey { get; init; }

    public required IReadOnlyList<CensusListSummary> Lists { get; init; }
}

public sealed record CernerCensusFile
{
    public required string FileName { get; init; }
    public required bool Readable { get; init; }
    public required int PatientCount { get; init; }
    public required IReadOnlyList<CensusPatient> Patients { get; init; }
}

public sealed record CernerCensusOutcome
{
    public required ConnectionResult Result { get; init; }
    public required IReadOnlyList<CernerCensusFile> Files { get; init; }
    public required bool AllFilesRead { get; init; }
    public required string UsernameHash { get; init; }
}

public sealed record CernerCensusResponse
{
    public required string RowVersion { get; init; }
    public string? DataHash { get; init; }
    public required IReadOnlyList<OnboardingTaskState> Tasks { get; init; }
    public required ConnectionResult Result { get; init; }
    public required bool AllFilesRead { get; init; }
    public required IReadOnlyList<CernerCensusFile> Files { get; init; }
}

public sealed record CensusReviewRequest
{
    public required CensusReviewAnswer Answer { get; init; }

    public string? UsernameHash { get; init; }
}


public sealed record SelectVendorRequest
{
    public required EhrVendor Vendor { get; init; }
}

public sealed record RenameFacilityRequest
{
    // Nullable because .NET 8 binds a JSON null to a non-nullable string; the service answers it
    // with 422 like an empty name.
    public required string? FacilityName { get; init; }
}
