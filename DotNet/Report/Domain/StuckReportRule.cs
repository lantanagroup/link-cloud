using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions;

namespace LantanaGroup.Link.Report.Domain;

/// <summary>
/// When a report counts as stuck: it has not finished, it is not soft-deleted, and the threshold has passed
/// since the date it was due to start finishing. For an ad hoc report (<see cref="ScheduleStatus.New"/>) that is
/// its creation; for any other report it is the later of its reporting period end and its creation. See
/// dev-docs/stuck-report-warning.md.
/// </summary>
/// <remarks>
/// Retention never removes a report that has not finished unless someone soft-deletes it (LEGLINK-1243), so a
/// stuck report keeps its clinical data until an administrator acts on it.
/// </remarks>
public static class StuckReportRule
{
    /// <summary>
    /// The moment before which a report's dates must fall for it to be stuck at <paramref name="now"/>: the
    /// creation date of every report, and also the reporting period end of a report that is not
    /// <see cref="ScheduleStatus.New"/>.
    /// </summary>
    public static DateTimeOffset Cutoff(DateTimeOffset now, TimeSpan threshold)
    {
        return now.ToUniversalTime() - threshold;
    }

    /// <summary>
    /// The date from which a report that never finishes counts as stuck, in UTC.
    /// </summary>
    /// <remarks>
    /// A <see cref="ScheduleStatus.New"/> report is an ad hoc report: it starts when it is requested and does
    /// not wait for its reporting period to end, so its threshold runs from its creation date alone
    /// (LEGLINK-2045). A scheduled report is created <see cref="ScheduleStatus.Scheduled"/> and moves to
    /// <see cref="ScheduleStatus.EndOfPeriod"/>; it cannot finish before its period ends, so its threshold runs
    /// from the later of the period end and the creation date.
    /// </remarks>
    /// <param name="status">
    /// The report's status. Only <see cref="ScheduleStatus.New"/> changes the date.
    /// </param>
    /// <param name="createDate">
    /// The report's creation date. Stored in UTC without an offset, so it is read as UTC whatever its kind.
    /// </param>
    /// <param name="reportEndDate">
    /// The end of the reporting period. Not used for a <see cref="ScheduleStatus.New"/> report.
    /// </param>
    /// <param name="threshold">
    /// The stuck threshold.
    /// </param>
    public static DateTimeOffset StuckDate(ScheduleStatus status,
                                           DateTime createDate,
                                           DateTimeOffset reportEndDate,
                                           TimeSpan threshold)
    {
        var created = new DateTimeOffset(DateTime.SpecifyKind(createDate, DateTimeKind.Utc));

        if (status == ScheduleStatus.New)
        {
            return created + threshold;
        }

        var ended = reportEndDate.ToUniversalTime();

        return (created > ended ? created : ended) + threshold;
    }

    /// <summary>
    /// The date the report became stuck, or null when it is not stuck at <paramref name="now"/>.
    /// </summary>
    /// <remarks>
    /// A report whose stuck date is exactly <paramref name="now"/> is not stuck yet, matching the search filter,
    /// which requires the dates it checks to be strictly before the cutoff.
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

        var stuckDate = StuckDate(status, createDate, reportEndDate, threshold);

        return stuckDate < now ? stuckDate : null;
    }
}
