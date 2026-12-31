using LantanaGroup.Link.Shared.Application.Models;

namespace LantanaGroup.Link.MeasureEvalFirely.Messages;

/// <summary>
/// The value of ResourcesNormalized, as Normalization writes it. The key is the facility id.
/// </summary>
public class ResourcesNormalizedValue
{
    public string? PatientId { get; set; }

    public string? QueryType { get; set; }

    public List<ScheduledReport>? ScheduledReports { get; set; }

    public string? ReportableEvent { get; set; }

    /// <summary>The key of the patient's resources in the resource cache. Also the correlation id.</summary>
    public string? CacheKey { get; set; }
}
