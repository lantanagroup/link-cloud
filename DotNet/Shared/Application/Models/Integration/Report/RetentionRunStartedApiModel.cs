namespace LantanaGroup.Link.Shared.Application.Models.Integration.Report;

/// <summary>
/// What a request for a retention run started.
/// </summary>
public class RetentionRunStartedApiModel
{
    /// <summary>
    /// The run's id. Null when no report was eligible, because nothing was recorded.
    /// </summary>
    public Guid? RunId { get; set; }

    /// <summary>
    /// The window used, as an ISO-8601 duration in months or days.
    /// </summary>
    public string Window { get; set; } = string.Empty;

    /// <summary>
    /// Reports that finished before this moment were eligible, in UTC.
    /// </summary>
    public DateTimeOffset CutoffDateTime { get; set; }

    /// <summary>
    /// How many cleanups the run was split into.
    /// </summary>
    public int CleanupCount { get; set; }

    /// <summary>
    /// How many reports those cleanups cover.
    /// </summary>
    public int ReportCount { get; set; }

    /// <summary>
    /// How many eligible reports were left out because another cleanup took them first.
    /// </summary>
    public int SkippedReportCount { get; set; }
}
