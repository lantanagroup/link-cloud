using System.Text.Json.Serialization;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;

public class CensusListResult
{
    public required string ListKey { get; set; }
    public required int PatientCount { get; set; }
    public required IReadOnlyList<CensusPatient> Patients { get; set; }
    public bool Simulated { get; set; }
}

public class CensusPatient
{
    public required string Id { get; set; }
    public string? Name { get; set; }
    public string? LastName { get; set; }
    public string? FirstName { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? AdmitDate { get; set; }
}

public class CensusListSummary
{
    public required string ListKey { get; set; }
    public required bool Found { get; set; }
    public int? PatientCount { get; set; }
}

public class PatientListQueryRequest
{
    public required string ListKey { get; set; }
}
