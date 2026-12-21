namespace LantanaGroup.Link.Shared.Application.Models.Integration.Report;

/// <summary>
/// One cleanup in a retention run.
/// </summary>
public class RetentionRunCleanupApiModel
{
    /// <summary>
    /// The cleanup's id.
    /// </summary>
    public Guid RetentionCleanupId { get; set; }

    /// <summary>
    /// The cleanup's status.
    /// </summary>
    public RetentionCleanupStatus Status { get; set; }

    /// <summary>
    /// Whether a service that Report still expects to answer has yet to reply to this cleanup.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Why the cleanup failed without asking any service. Null otherwise.
    /// </summary>
    public string? FailureReason { get; set; }

    /// <summary>
    /// When the cleanup was recorded, in UTC.
    /// </summary>
    public DateTimeOffset InitiatedDateTime { get; set; }

    /// <summary>
    /// When every service had completed every report, in UTC. Null until then.
    /// </summary>
    public DateTimeOffset? CompletedDateTime { get; set; }

    /// <summary>
    /// How many reports the cleanup covers.
    /// </summary>
    public int ReportCount { get; set; }

    /// <summary>
    /// What each service answered, by service name. Empty when no service was asked.
    /// </summary>
    public List<RetentionRunServiceApiModel> Services { get; set; } = [];
}
