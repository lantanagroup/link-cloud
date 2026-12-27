using System.Runtime.Serialization;
namespace Automation.UI.Models;

[DataContract]
public class OrganizationResourceMapTemplate
{
    [DataMember]
    public Guid Id { get; set; } = Guid.NewGuid();
    [DataMember]
    public string Name { get; set; } = string.Empty;
    [DataMember]
    public string? Description { get; set; }
    [DataMember]
    public bool IsSystem { get; set; }
    [DataMember]
    public bool IsDefault { get; set; }
    [DataMember]
    public List<OrganizationResourceMapCondition> Conditions { get; set; } = [];
    [DataMember]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[DataContract]
public class OrganizationResourceMapCondition
{
    [DataMember]
    public string FhirPath { get; set; } = string.Empty;
    [DataMember]
    public int Priority { get; set; } = 1;
}
