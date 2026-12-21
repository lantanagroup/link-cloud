using LantanaGroup.Link.Shared.Application.Models.Retention;

namespace LantanaGroup.Link.Report.Domain.Models;

/// <summary>
/// One retention run to carry out: the window and cutoff that select its reports, and who started it.
/// </summary>
public sealed record RetentionRunRequest
{
    /// <summary>
    /// The id every cleanup in the run shares.
    /// </summary>
    public required Guid RunId { get; init; }

    /// <summary>
    /// The retention window, recorded on every report the run selects.
    /// </summary>
    public required RetentionWindow Window { get; init; }

    /// <summary>
    /// The cutoff for <see cref="Window"/>, in UTC, computed once for the whole run.
    /// </summary>
    public required DateTimeOffset CutoffDateTime { get; init; }

    /// <summary>
    /// What started the run.
    /// </summary>
    public required RetentionInitiatedBy InitiatedBy { get; init; }

    /// <summary>
    /// The user id of whoever started the run.
    /// </summary>
    public required string InitiatedByUserId { get; init; }

    /// <summary>
    /// The display name of whoever started the run, as it is now.
    /// </summary>
    public required string InitiatedByUserName { get; init; }
}
