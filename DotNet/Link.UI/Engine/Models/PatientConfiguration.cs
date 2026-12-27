using System.Runtime.Serialization;
using LantanaGroup.Automation.Generation;

namespace Automation.UI.Models;

/// <summary>
/// Named, reusable patient generation shape. A scenario cohort references this
/// by id (live). Clone to freeze a copy.
/// </summary>
[DataContract]
public sealed class PatientConfiguration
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
    /// Derived from <see cref="Intent"/> (any measure predicted qualifying). Display cache.
    /// </summary>
    [DataMember]
    public MeasureEligibility CohortQualification { get; set; } = MeasureEligibility.Qualifying;

    /// <summary>
    /// Derived per-measure IP prediction from <see cref="Intent"/>. Display cache.
    /// </summary>
    [DataMember]
    public Dictionary<ProfiledMeasureType, MeasureEligibility> MeasureEligibilities { get; set; } = new();
    /// <summary>
    /// Admit/discharge placement relative to the scenario report period.
    /// Saved on the configuration so reuse does not depend on the cohort row.
    /// </summary>
    [DataMember]
    public ScheduledInpatientPattern? ScheduledInpatientPattern { get; set; }
    [DataMember]
    public List<string> ClinicalScenarioIds { get; set; } = [];
    [DataMember]
    public int ResourcesPerPatientMin { get; set; } = 50;
    [DataMember]
    public int ResourcesPerPatientMax { get; set; } = 100;

    [DataMember]
    public PatientGenerationIntent Intent { get; set; } = new();
}
