using System.Runtime.Serialization;
using LantanaGroup.Automation.Generation;

namespace Automation.UI.Models;

/// <summary>
/// A reusable FHIR measure definition used by automation runs.
/// System rows are seeded from embedded bundles and are immutable (clone to customize).
/// Custom rows require a <see cref="GenerationFamily"/> so patient generation
/// stays within what Automation can produce. ABS instance prediction reads this
/// template's <see cref="BundleJson"/> CQL at run time.
/// </summary>
[DataContract]
public sealed class MeasureTemplate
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
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Closed set of patient-generation rules Automation can apply.
    /// Instance-level ABS prediction uses <see cref="BundleJson"/> CQL instead.
    /// </summary>
    [DataMember]
    public ProfiledMeasureType GenerationFamily { get; set; } =
        ProfiledMeasureType.NhsnAcuteCareHospitalMonthlyInitialPopulation;

    /// <summary>
    /// FHIR transaction Bundle JSON (Measure + Library + ValueSet + CodeSystem).
    /// </summary>
    [DataMember]
    public string BundleJson { get; set; } = string.Empty;

    [DataMember]
    public string? MeasureId { get; set; }
    [DataMember]
    public string? CanonicalUrl { get; set; }
    [DataMember]
    public string? Version { get; set; }
    [DataMember]
    public string? MeasureDate { get; set; }
    [DataMember]
    public string? Status { get; set; }
}
