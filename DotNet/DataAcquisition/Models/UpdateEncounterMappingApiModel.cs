using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;

namespace LantanaGroup.Link.DataAcquisition.Models;

[ExcludeFromCodeCoverage]
public class UpdateEncounterMappingApiModel
{
    [Required]
    public bool? MappedToOrg { get; set; }
}
