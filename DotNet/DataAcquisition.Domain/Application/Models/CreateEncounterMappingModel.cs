using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;

namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Models;

[ExcludeFromCodeCoverage]
public class CreateEncounterMappingModel
{
    [Required(ErrorMessage = "Facility ID is required.")]
    public string FacilityId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Patient ID is required.")]
    public string PatientId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Encounter ID is required.")]
    public string EncounterId { get; set; } = string.Empty;
    
    public bool MappedToOrg { get; set; }
    public List<int>? OrganizationLocationMappingIds { get; set; }
}
