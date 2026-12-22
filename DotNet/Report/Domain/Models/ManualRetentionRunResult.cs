using LantanaGroup.Link.Report.Domain.Enums;

namespace LantanaGroup.Link.Report.Domain.Models;

/// <summary>
/// The answer to an administrator's request for a retention run.
/// </summary>
public sealed record ManualRetentionRunResult
{
    /// <summary>
    /// How the request ended.
    /// </summary>
    public required ManualRetentionRunStatus Status { get; init; }

    /// <summary>
    /// The run that was carried out. Null when none was attempted.
    /// </summary>
    public RetentionRunRequest? Run { get; init; }

    /// <summary>
    /// What the run requested. Null when none was attempted.
    /// </summary>
    public RetentionRunOutcome? Outcome { get; init; }

    /// <summary>
    /// The run that caused a refusal. Null otherwise, and when the other run had not recorded a cleanup yet.
    /// </summary>
    public ActiveRetentionRun? ActiveRun { get; init; }

    /// <summary>
    /// Why the request failed. Null otherwise.
    /// </summary>
    public string? FailureReason { get; init; }
}
