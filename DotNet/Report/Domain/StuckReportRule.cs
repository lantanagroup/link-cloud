using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions;

namespace LantanaGroup.Link.Report.Domain;

/// <summary>
/// When a report counts as stuck: it has not finished, it is not soft-deleted, and the threshold has passed
/// since the later of its reporting period end and its creation. See dev-docs/stuck-report-warning.md.
/// </summary>
/// <remarks>
/// Retention never removes a report that has not finished unless someone soft-deletes it (LEGLINK-1243), so a
/// stuck report keeps its clinical data until an administrator acts on it.
/// </remarks>
public static class StuckReportRule
{
    /// <summary>
    /// The moment before which both the reporting period end and the creation date must fall for a report to
    /// be stuck at <paramref name="now"/>.
    /// </summary>
    public static DateTimeOffset Cutoff(DateTimeOffset now, TimeSpan threshold)
    {
        return now.ToUniversalTime() - threshold;
    }

    /// <summary>
    /// The date from which a report that never finishes counts as stuck: the later of its reporting period end
    /// and its creation date, plus the threshold. In UTC.
    /// </summary>
    /// <param name="createDate">
    /// The report's creation date. Stored in UTC without an offset, so it is read as UTC whatever its kind.
    /// </param>
    /// <param name="reportEndDate">
    /// The end of the reporting period.
    /// </param>
    /// <param name="threshold">
    /// The stuck threshold.
    /// </param>
    public static DateTimeOffset StuckDate(DateTime createDate, DateTimeOffset reportEndDate, TimeSpan threshold)
    {
        var created = new DateTimeOffset(DateTime.SpecifyKind(createDate, DateTimeKind.Utc));
        var ended = reportEndDate.ToUniversalTime();

        return (created > ended ? created : ended) + threshold;
    }

    /// <summary>
    /// The date the report became stuck, or null when it is not stuck at <paramref name="now"/>.
    /// </summary>
    /// <remarks>
    /// A report whose stuck date is exactly <paramref name="now"/> is not stuck yet, matching the search filter,
    /// which requires both dates to be strictly before the cutoff.
    /// </remarks>
    public static DateTimeOffset? StuckSince(ScheduleStatus status,
                                             bool? isDeleted,
                                             DateTime createDate,
                                             DateTimeOffset reportEndDate,
                                             TimeSpan threshold,
                                             DateTimeOffset now)
    {
        if (status.IsTerminal() || isDeleted == true)
        {
            return null;
        }

        var stuckDate = StuckDate(createDate, reportEndDate, threshold);

        return stuckDate < now ? stuckDate : null;
    }
}
