using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Shared.Application.Models.Retention;

namespace LantanaGroup.Link.Report.Models;

/// <summary>
/// One retention run in the cleanup history.
/// </summary>
public record RetentionRunModel
{
    /// <summary>
    /// The run's id.
    /// </summary>
    public required Guid RunId { get; init; }

    /// <summary>
    /// What started the run.
    /// </summary>
    public required RetentionInitiatedBy InitiatedBy { get; init; }

    /// <summary>
    /// The display name of whoever started the run.
    /// </summary>
    public required string InitiatedByUserName { get; init; }

    /// <summary>
    /// The window that selected the reports, as an ISO-8601 duration in months or days. Null when no window
    /// selected them.
    /// </summary>
    public string? Window { get; init; }

    /// <summary>
    /// Reports that finished before this moment were eligible, in UTC.
    /// </summary>
    public required DateTimeOffset CutoffDateTime { get; init; }

    /// <summary>
    /// The status of every service's results together. It can be Partial or Failed while other services still
    /// work; see <see cref="IsActive"/>.
    /// </summary>
    public required RetentionCleanupStatus Status { get; init; }

    /// <summary>
    /// Whether a service in <c>Retention:Participants</c> has still to reply. A new manual run is refused while any
    /// scheduled or manual run is active.
    /// </summary>
    public required bool IsActive { get; init; }

    /// <summary>
    /// When the run recorded its first cleanup, in UTC.
    /// </summary>
    public required DateTimeOffset StartedDateTime { get; init; }

    /// <summary>
    /// When the last cleanup completed, in UTC. Null unless every cleanup in the run completed.
    /// </summary>
    public DateTimeOffset? CompletedDateTime { get; init; }

    /// <summary>
    /// How many reports the run covers.
    /// </summary>
    public required int ReportCount { get; init; }
}
