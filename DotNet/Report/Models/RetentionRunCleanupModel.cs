using LantanaGroup.Link.Report.Domain.Enums;

namespace LantanaGroup.Link.Report.Models;

/// <summary>
/// One cleanup in a retention run.
/// </summary>
public sealed record RetentionRunCleanupModel
{
    /// <summary>
    /// The cleanup's id, which is also the <c>RetentionCleanupId</c> on its Kafka messages.
    /// </summary>
    public required Guid RetentionCleanupId { get; init; }

    /// <summary>
    /// The cleanup's status.
    /// </summary>
    public required RetentionCleanupStatus Status { get; init; }

    /// <summary>
    /// Whether a service that Report still expects to answer has yet to reply to this cleanup.
    /// </summary>
    public required bool IsActive { get; init; }

    /// <summary>
    /// Why the cleanup failed without asking any service. Null otherwise.
    /// </summary>
    public string? FailureReason { get; init; }

    /// <summary>
    /// When the cleanup was recorded, in UTC.
    /// </summary>
    public required DateTimeOffset InitiatedDateTime { get; init; }

    /// <summary>
    /// When every service had completed every report, in UTC. Null until then.
    /// </summary>
    public DateTimeOffset? CompletedDateTime { get; init; }

    /// <summary>
    /// How many reports the cleanup covers.
    /// </summary>
    public required int ReportCount { get; init; }

    /// <summary>
    /// What each service answered, by service name. Empty when no service was asked.
    /// </summary>
    public required IReadOnlyList<RetentionRunServiceModel> Services { get; init; }
}
