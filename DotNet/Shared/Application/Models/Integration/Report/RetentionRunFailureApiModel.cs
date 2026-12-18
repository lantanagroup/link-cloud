namespace LantanaGroup.Link.Shared.Application.Models.Integration.Report;

/// <summary>
/// One result a service could not complete.
/// </summary>
public class RetentionRunFailureApiModel
{
    /// <summary>
    /// The report. Null when the service answers once for the whole cleanup.
    /// </summary>
    public Guid? ReportScheduleId { get; set; }

    /// <summary>
    /// The report's facility. Null when <see cref="ReportScheduleId"/> is.
    /// </summary>
    public string? FacilityId { get; set; }

    /// <summary>
    /// The service's description of the failure.
    /// </summary>
    public string? ErrorMessage { get; set; }
}
