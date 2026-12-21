using LantanaGroup.Link.Shared.Application.Models.Retention;

namespace LantanaGroup.Link.Shared.Application.Models.Integration.Report;

/// <summary>
/// One retention run in the cleanup history.
/// </summary>
public class RetentionRunApiModel
{
    /// <summary>
    /// The run's id.
    /// </summary>
    public Guid RunId { get; set; }

    /// <summary>
    /// What started the run.
    /// </summary>
    public RetentionInitiatedBy InitiatedBy { get; set; }

    /// <summary>
    /// The display name of whoever started the run.
    /// </summary>
    public string InitiatedByUserName { get; set; } = string.Empty;

    /// <summary>
    /// The window that selected the reports, as an ISO-8601 duration. Null when no window selected them.
    /// </summary>
    public string? Window { get; set; }

    /// <summary>
    /// Reports that finished before this moment were eligible, in UTC.
    /// </summary>
    public DateTimeOffset CutoffDateTime { get; set; }

    /// <summary>
    /// The status of every service's results together. It can be Partial or Failed while other services still work.
    /// </summary>
    public RetentionCleanupStatus Status { get; set; }

    /// <summary>
    /// Whether a service that Report still expects to answer has yet to reply. A new manual run is refused until this
    /// is false for every run. False with an InProgress status means a service left the configuration unanswered.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// When the run recorded its first cleanup, in UTC.
    /// </summary>
    public DateTimeOffset StartedDateTime { get; set; }

    /// <summary>
    /// When the last cleanup completed, in UTC. Null unless every cleanup completed, so a run that finished with
    /// a failure has none. Use <see cref="IsActive"/> to tell whether a run is over.
    /// </summary>
    public DateTimeOffset? CompletedDateTime { get; set; }

    /// <summary>
    /// How many reports the run covers.
    /// </summary>
    public int ReportCount { get; set; }
}
