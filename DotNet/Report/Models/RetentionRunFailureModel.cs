namespace LantanaGroup.Link.Report.Models;

/// <summary>
/// One result a service could not complete.
/// </summary>
/// <param name="ReportScheduleId">
/// The report. Null when the service answers once for the whole cleanup.
/// </param>
/// <param name="FacilityId">
/// The report's facility. Null when <paramref name="ReportScheduleId"/> is.
/// </param>
/// <param name="ErrorMessage">
/// The service's description of the failure.
/// </param>
public sealed record RetentionRunFailureModel(Guid? ReportScheduleId, string? FacilityId, string? ErrorMessage);
