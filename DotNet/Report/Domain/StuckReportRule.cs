using LantanaGroup.Link.Shared.Application.Enums.Reporting;

namespace LantanaGroup.Link.Report.Domain;

/// <summary>
/// When a report counts as stuck: it has not finished (its report status is <see cref="ReportStatus.Pending"/>),
/// it is not soft-deleted, and the threshold has passed since the date it was due to start finishing. For an
/// ad hoc report that is its creation; for any other report it is the later of its reporting period end and
/// its creation. See dev-docs/stuck-report-warning.md.
/// </summary>
/// <remarks>
/// <para>
/// The rule reads the report status, not the older schedule status. A report whose patients have all finished
/// has a report status of Completed, CompletedNotSubmitted or Failure and is never stuck. A report with no
/// report status is not stuck either: nothing says it has not finished.
/// </para>
/// <para>
/// Retention never removes a report that has not finished unless someone soft-deletes it (LEGLINK-1243), so a
/// stuck report keeps its clinical data until an administrator acts on it.
/// </para>
/// </remarks>
public static class StuckReportRule
{
    /// <summary>
    /// The moment before which a report's dates must fall for it to be stuck at <paramref name="now"/>: the
    /// creation date of every report, and also the reporting period end of a report that is not ad hoc.
    /// </summary>
    public static DateTimeOffset Cutoff(DateTimeOffset now, TimeSpan threshold)
    {
        return now.ToUniversalTime() - threshold;
    }

    /// <summary>
    /// The date from which a report that never finishes counts as stuck, in UTC.
    /// </summary>
    /// <remarks>
    /// An ad hoc report starts when it is requested and does not wait for its reporting period to end, so its
    /// threshold runs from its creation date alone (LEGLINK-2045). A scheduled report cannot finish before its
    /// period ends, so its threshold runs from the later of the period end and the creation date.
    /// </remarks>
    /// <param name="isAdHoc">
    /// Whether the report is ad hoc: its <c>AdHocType</c> is set. Only this changes the date.
    /// </param>
    /// <param name="createDate">
    /// The report's creation date. Stored in UTC without an offset, so it is read as UTC whatever its kind.
    /// </param>
    /// <param name="reportEndDate">
    /// The end of the reporting period. Not used for an ad hoc report.
    /// </param>
    /// <param name="threshold">
    /// The stuck threshold.
    /// </param>
    public static DateTimeOffset StuckDate(bool isAdHoc,
                                           DateTime createDate,
                                           DateTimeOffset reportEndDate,
                                           TimeSpan threshold)
    {
        var created = new DateTimeOffset(DateTime.SpecifyKind(createDate, DateTimeKind.Utc));

        if (isAdHoc)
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
    public static DateTimeOffset? StuckSince(ReportStatus? reportStatus,
                                             bool? isDeleted,
                                             bool isAdHoc,
                                             DateTime createDate,
                                             DateTimeOffset reportEndDate,
                                             TimeSpan threshold,
                                             DateTimeOffset now)
    {
        if (reportStatus != ReportStatus.Pending || isDeleted == true)
        {
            return null;
        }

        var stuckDate = StuckDate(isAdHoc, createDate, reportEndDate, threshold);

        return stuckDate < now ? stuckDate : null;
    }
}
