using System.Text.Json.Serialization;

namespace LantanaGroup.Link.Shared.Application.Enums.Reporting;

/// <summary>
/// The report lifecycle. Pending, Completed, CompletedNotSubmitted and Failure are derived from its
/// patients' reporting statuses. Canceled is not derived: it is stored when an admin aborts a report that
/// is in progress.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportStatus
{
    Pending,
    Completed,
    CompletedNotSubmitted,
    Failure,
    Canceled
}
