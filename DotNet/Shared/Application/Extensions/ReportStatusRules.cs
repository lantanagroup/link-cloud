using LantanaGroup.Link.Shared.Application.Enums.Reporting;

namespace LantanaGroup.Link.Shared.Application.Extensions;

/// <summary>
/// What can be done with a report, decided from its <see cref="ReportStatus"/> and never from the older
/// <c>ScheduleStatus</c>. One place, so the Report service, the Admin BFF and the Submission service cannot
/// each grow a rule of their own.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="ReportStatus.Pending"/> covers two different reports, and only
/// <c>EndOfReportPeriodJobHasRun</c> tells them apart:
/// </para>
/// <list type="bullet">
/// <item>false: a recurring report whose reporting period is still open. Its end-of-period job has not run,
/// so it can be cleaned up by removing that job.</item>
/// <item>true: a report that is in progress. A recurring report gets it when its period ends; an ad hoc
/// report is created with it, whatever its dates. Such a report is stopped with Abort, not cleaned up.</item>
/// </list>
/// <para>
/// <see cref="ReportStatus.Canceled"/> is an aborted report: one deleted while it was in progress. Abort
/// stores it. Its work was stopped part way, so nothing more can be done with it, and every rule is false
/// for it. A report aborted before Canceled was stored is still Pending with its end-of-period job run, and
/// deleted; the rules treat it the same way.
/// </para>
/// <para>
/// Every rule is also false for a report that has no status (one created before the status existed and not
/// yet backfilled): nothing is assumed about a report whose lifecycle is unknown.
/// </para>
/// </remarks>
public static class ReportStatusRules
{
    /// <summary>
    /// Why a soft-deleted report that was in progress cannot be restored. The same text as
    /// <see cref="ScheduleStatusExtensions.RestoreBlockedDetail"/>, which callers already match on.
    /// </summary>
    public const string RestoreBlockedDetail = ScheduleStatusExtensions.RestoreBlockedDetail;

    /// <summary>Why a soft-deleted report with no status cannot be restored.</summary>
    public const string RestoreNoStatusDetail = "This report has no report status, so it cannot be restored.";

    /// <summary>Pending, and no longer waiting for a reporting period to end.</summary>
    public static bool IsInProgress(ReportStatus? status, bool endOfReportPeriodJobHasRun) =>
        status == ReportStatus.Pending && endOfReportPeriodJobHasRun;

    /// <summary>Pending, and its end-of-period job has not run yet.</summary>
    public static bool IsAwaitingPeriodEnd(ReportStatus? status, bool endOfReportPeriodJobHasRun) =>
        status == ReportStatus.Pending && !endOfReportPeriodJobHasRun;

    /// <summary>
    /// Every patient reached a final status after the period closed. <see cref="ReportStatus.Failure"/>
    /// is finished too: nothing is still running, although some patients failed.
    /// </summary>
    public static bool HasFinished(ReportStatus? status) =>
        status is ReportStatus.Completed or ReportStatus.CompletedNotSubmitted or ReportStatus.Failure;

    /// <summary>Only a report that is in progress, and not already deleted, can be aborted.</summary>
    public static bool CanAbort(ReportStatus? status, bool endOfReportPeriodJobHasRun, bool isDeleted) =>
        !isDeleted && IsInProgress(status, endOfReportPeriodJobHasRun);

    /// <summary>A finished report, or one still waiting for its period to end, can be soft-deleted.</summary>
    public static bool CanCleanUp(ReportStatus? status, bool endOfReportPeriodJobHasRun, bool isDeleted) =>
        !isDeleted && (HasFinished(status) || IsAwaitingPeriodEnd(status, endOfReportPeriodJobHasRun));

    /// <summary>
    /// A soft-deleted report can be restored unless it was in progress when it was deleted: that is an
    /// aborted report, and its work was stopped part way.
    /// </summary>
    public static bool CanRestore(ReportStatus? status, bool endOfReportPeriodJobHasRun, bool isDeleted) =>
        isDeleted && (HasFinished(status) || IsAwaitingPeriodEnd(status, endOfReportPeriodJobHasRun));

    /// <summary>Why <see cref="CanRestore"/> refuses a soft-deleted report, or null when it does not.</summary>
    public static string? RestoreBlockedReason(ReportStatus? status, bool endOfReportPeriodJobHasRun)
    {
        if (CanRestore(status, endOfReportPeriodJobHasRun, isDeleted: true))
        {
            return null;
        }

        return status is null ? RestoreNoStatusDetail : RestoreBlockedDetail;
    }

    /// <summary>Only a finished report that is not deleted can be rerun.</summary>
    public static bool CanRerun(ReportStatus? status, bool isDeleted) => !isDeleted && HasFinished(status);

    /// <summary>
    /// Whether the report's files can be downloaded as the finished report.
    /// </summary>
    /// <remarks>
    /// The status alone is not enough. It turns Completed as soon as the last patient is final, which is
    /// before the manifest is written, and it stays Completed if writing the manifest fails. The completed
    /// date is stamped only once the report's files are whole. A <see cref="ReportStatus.Failure"/> report
    /// never gets a manifest, so it has nothing to download.
    /// </remarks>
    public static bool CanDownload(ReportStatus? status, DateTimeOffset? completedDate) =>
        status is (ReportStatus.Completed or ReportStatus.CompletedNotSubmitted) && completedDate.HasValue;

    /// <summary>
    /// Whether one patient's files can be downloaded: the patient was submitted, or finished in a report
    /// whose submission was skipped.
    /// </summary>
    public static bool CanDownloadPatientFiles(PatientReportingStatus? status) =>
        status is PatientReportingStatus.Submitted or PatientReportingStatus.NotSubmitted;
}
