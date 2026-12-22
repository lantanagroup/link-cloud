namespace LantanaGroup.Link.Report.Domain.Enums;

/// <summary>
/// What a retention cleanup did to one report, once that is known. See dev-docs/retention-audit.md.
/// </summary>
public enum RetentionReportOutcome
{
    /// <summary>
    /// Every report-scoped participant completed the report.
    /// </summary>
    Completed = 0,

    /// <summary>
    /// At least one report-scoped participant failed the report.
    /// </summary>
    Failed = 1
}
