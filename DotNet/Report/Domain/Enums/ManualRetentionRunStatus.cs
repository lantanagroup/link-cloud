namespace LantanaGroup.Link.Report.Domain.Enums;

/// <summary>
/// How an administrator's request for a retention run ended.
/// </summary>
public enum ManualRetentionRunStatus
{
    /// <summary>
    /// At least one cleanup was requested.
    /// </summary>
    Started = 0,

    /// <summary>
    /// No report was past the window, so nothing was recorded.
    /// </summary>
    NothingEligible = 1,

    /// <summary>
    /// Another run is still in progress, so nothing was recorded.
    /// </summary>
    Refused = 2,

    /// <summary>
    /// The retention configuration is invalid, or the run stopped before it requested any cleanup.
    /// </summary>
    Failed = 3
}
