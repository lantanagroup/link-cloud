namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;

public sealed record CensusPullOutcome
{
    public required bool AllListsFound { get; init; }
    public string? FailedListKey { get; init; }
    public required IReadOnlyList<CensusListSummary> Lists { get; init; }
}
