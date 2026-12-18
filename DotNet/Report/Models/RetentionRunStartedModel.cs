namespace LantanaGroup.Link.Report.Models;

/// <summary>
/// What a request for a retention run started.
/// </summary>
public sealed record RetentionRunStartedModel
{
    /// <summary>
    /// The run's id. Null when no report was eligible, because nothing was recorded.
    /// </summary>
    public Guid? RunId { get; init; }

    /// <summary>
    /// The window used, as an ISO-8601 duration in months or days.
    /// </summary>
    public required string Window { get; init; }

    /// <summary>
    /// Reports that finished before this moment were eligible, in UTC.
    /// </summary>
    public required DateTimeOffset CutoffDateTime { get; init; }

    /// <summary>
    /// How many cleanups the run was split into.
    /// </summary>
    public required int CleanupCount { get; init; }

    /// <summary>
    /// How many reports those cleanups cover.
    /// </summary>
    public required int ReportCount { get; init; }

    /// <summary>
    /// How many eligible reports were left out because another cleanup took them first.
    /// </summary>
    public required int SkippedReportCount { get; init; }
}
