namespace LantanaGroup.Link.Shared.Application.Models.Integration.Report;

/// <summary>
/// One retention run with its cleanups and what each service answered.
/// </summary>
public class RetentionRunDetailApiModel : RetentionRunApiModel
{
    /// <summary>
    /// The cleanups the run was split into, oldest first.
    /// </summary>
    public List<RetentionRunCleanupApiModel> Cleanups { get; set; } = [];
}
