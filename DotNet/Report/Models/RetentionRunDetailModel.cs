namespace LantanaGroup.Link.Report.Models;

/// <summary>
/// One retention run with its cleanups and what each service answered.
/// </summary>
public sealed record RetentionRunDetailModel : RetentionRunModel
{
    /// <summary>
    /// The cleanups the run was split into, oldest first.
    /// </summary>
    public required IReadOnlyList<RetentionRunCleanupModel> Cleanups { get; init; }
}
