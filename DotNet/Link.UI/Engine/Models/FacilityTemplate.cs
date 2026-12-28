using System.Runtime.Serialization;
namespace Automation.UI.Models;

/// <summary>
/// A reusable facility configuration. A scenario in facility mode uses one of these
/// and does not also pick query plan, normalization, organization resource map, or vendor.
/// </summary>
[DataContract]
public sealed class FacilityTemplate
{
    [DataMember]
    public Guid Id { get; set; } = Guid.NewGuid();
    [DataMember]
    public string Name { get; set; } = string.Empty;
    [DataMember]
    public string? Description { get; set; }

    /// <summary>Seeded template. View and clone only.</summary>
    [DataMember]
    public bool IsSystem { get; set; }

    /// <summary>
    /// The shared config system scenarios use. Only the system-default template is default.
    /// </summary>
    [DataMember]
    public bool IsDefault { get; set; }

    /// <summary>
    /// Tenant vendor name posted when the run creates the facility.
    /// Empty means the run does not send a vendor.
    /// </summary>
    [DataMember]
    public string? VendorName { get; set; }

    [DataMember]
    public Guid? QueryPlanTemplateId { get; set; }
    [DataMember]
    public Guid? NormalizationSuiteId { get; set; }
    [DataMember]
    public Guid? OrganizationResourceMapTemplateId { get; set; }

    /// <summary>
    /// When false, the run does not post an organization-location configuration,
    /// even if <see cref="OrganizationResourceMapTemplateId"/> is set.
    /// </summary>
    [DataMember]
    public bool EnableOrganizationLocationMapping { get; set; }

    [DataMember]
    public List<Guid> AllowedPatientConfigurationIds { get; set; } = [];

    /// <summary>
    /// When false, scenario cohorts may only use <see cref="AllowedPatientConfigurationIds"/>.
    /// </summary>
    [DataMember]
    public bool AllowPatientConfigurationsOutsideSet { get; set; } = true;

    [DataMember]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
