using LantanaGroup.Link.Report.Domain.Enums;

namespace LantanaGroup.Link.Report.Models;

/// <summary>
/// What one service answered for a cleanup.
/// </summary>
public sealed record RetentionRunServiceModel
{
    /// <summary>
    /// The service's name.
    /// </summary>
    public required string ServiceName { get; init; }

    /// <summary>
    /// Whether the service answers once for each report or once for the whole cleanup.
    /// </summary>
    public required RetentionParticipantScope Scope { get; init; }

    /// <summary>
    /// The status of the service's results together.
    /// </summary>
    public required RetentionCleanupStatus Status { get; init; }

    /// <summary>
    /// Whether Report still waits for this service. False with a pending result means that the service left
    /// <c>Retention:Participants</c> before it answered.
    /// </summary>
    public required bool IsActive { get; init; }

    /// <summary>
    /// Results the service has not sent yet.
    /// </summary>
    public required int PendingCount { get; init; }

    /// <summary>
    /// Results the service completed.
    /// </summary>
    public required int CompletedCount { get; init; }

    /// <summary>
    /// Results the service could not complete.
    /// </summary>
    public required int FailedCount { get; init; }

    /// <summary>
    /// How many records the service says it deleted, including before a failure.
    /// </summary>
    public required long RecordsAffected { get; init; }

    /// <summary>
    /// When the service finished its last result, in UTC. Null while one is pending.
    /// </summary>
    public DateTimeOffset? CompletedDateTime { get; init; }

    /// <summary>
    /// The failed results and their errors.
    /// </summary>
    public required IReadOnlyList<RetentionRunFailureModel> Failures { get; init; }
}
