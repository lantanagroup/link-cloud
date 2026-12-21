namespace LantanaGroup.Link.Shared.Application.Models.Integration.Report;

/// <summary>
/// What one service answered for a cleanup.
/// </summary>
public class RetentionRunServiceApiModel
{
    /// <summary>
    /// The service's name.
    /// </summary>
    public string ServiceName { get; set; } = string.Empty;

    /// <summary>
    /// Whether the service answers once for each report or once for the whole cleanup.
    /// </summary>
    public RetentionParticipantScope Scope { get; set; }

    /// <summary>
    /// The status of the service's results together.
    /// </summary>
    public RetentionCleanupStatus Status { get; set; }

    /// <summary>
    /// Whether Report still waits for this service. False with a pending result means that the service left
    /// <c>Retention:Participants</c> before it answered.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Results the service has not sent yet.
    /// </summary>
    public int PendingCount { get; set; }

    /// <summary>
    /// Results the service completed.
    /// </summary>
    public int CompletedCount { get; set; }

    /// <summary>
    /// Results the service could not complete.
    /// </summary>
    public int FailedCount { get; set; }

    /// <summary>
    /// How many records the service says it deleted, including before a failure.
    /// </summary>
    public long RecordsAffected { get; set; }

    /// <summary>
    /// When the service finished its last result, in UTC. Null while one is pending.
    /// </summary>
    public DateTimeOffset? CompletedDateTime { get; set; }

    /// <summary>
    /// The failed results and their errors.
    /// </summary>
    public List<RetentionRunFailureApiModel> Failures { get; set; } = [];
}
