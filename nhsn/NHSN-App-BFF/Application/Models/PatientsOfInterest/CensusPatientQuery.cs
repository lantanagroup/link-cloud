using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;

public sealed record CensusPatientQuery
{
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public string? Search { get; init; }
    public CensusPatientSort SortBy { get; init; } = CensusPatientSort.Id;
    public bool Descending { get; init; }
}
