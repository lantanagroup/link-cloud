/**
 * The lifecycle status of a report, as the Report service serializes it (by name), and what can be done
 * with a report in each one.
 *
 * This replaces the older ScheduleStatus (New, Scheduled, EndOfPeriod, Submitted) on the report screens:
 * nothing here reads it. The rules mirror ReportStatusRules in DotNet/Shared, which the Report service, the
 * Admin BFF and the Submission service enforce, so a control the screen offers is one the service accepts.
 *
 * Pending covers two different reports, and only endOfReportPeriodJobHasRun tells them apart:
 *   - false: a recurring report whose reporting period is still open. It can be cleaned up.
 *   - true:  a report that is in progress. A recurring report gets it when its period ends; an ad hoc report
 *            is created with it, whatever its dates. It is stopped with Abort, not cleaned up.
 *
 * Canceled is an aborted report: one deleted while it was in progress. Abort stores it. Its work was stopped
 * part way, so nothing more can be done with it, and every rule is false for it. A report aborted before
 * Canceled was stored is still Pending with the flag true, and deleted; the rules treat it the same way.
 *
 * Every rule is also false for a report with no status (one created before the status existed and not yet
 * backfilled): nothing is assumed about a report whose lifecycle is unknown.
 */
export enum ReportStatus {
  Pending = 'Pending',
  Completed = 'Completed',
  /** Finished, but requested with bypassSubmission, so nothing was published externally. */
  CompletedNotSubmitted = 'CompletedNotSubmitted',
  /** Finished, and at least one patient failed. */
  Failure = 'Failure',
  /** Aborted: an admin stopped it while it was in progress. Such a report is always deleted. */
  Canceled = 'Canceled'
}

export interface ReportStatusDisplay {
  label: string;
  class: string;
}

/**
 * How each status is shown: the text, and the badge classes src/styles/report-status.scss defines.
 *
 * Typed as a complete Record so adding a ReportStatus member fails the build until it is given both.
 */
const REPORT_STATUS_DISPLAY: Record<ReportStatus, ReportStatusDisplay> = {
  [ReportStatus.Pending]: { label: 'Pending', class: 'report-status report-status-pending' },
  [ReportStatus.Completed]: { label: 'Completed', class: 'report-status report-status-completed' },
  [ReportStatus.CompletedNotSubmitted]: {
    label: 'Completed (Submission Skipped)',
    class: 'report-status report-status-completedNotSubmitted'
  },
  [ReportStatus.Failure]: { label: 'Failure', class: 'report-status report-status-failure' },
  [ReportStatus.Canceled]: { label: 'Canceled', class: 'report-status report-status-canceled' }
};

/** Shown for a report that has no status: one created before the status existed and not yet backfilled. */
export const NO_REPORT_STATUS_LABEL = 'Not recorded';

/** Status filter options. A Canceled report is always deleted, so that one finds reports only with deleted reports shown. */
export const REPORT_STATUS_OPTIONS: string[] = [
  ReportStatus.Pending,
  ReportStatus.Completed,
  ReportStatus.CompletedNotSubmitted,
  ReportStatus.Failure,
  ReportStatus.Canceled
];

/** Shown on a disabled Restore control, and returned by the restore API, for a report that was aborted. */
export const RESTORE_BLOCKED_REASON = 'Reports deleted mid flight cannot be restored.';

/** Shown on a disabled Restore control, and returned by the restore API, for a report with no status. */
export const RESTORE_NO_STATUS_REASON = 'This report has no report status, so it cannot be restored.';

/** The fields of a report that decide what can be done with it. */
export interface ReportLifecycle {
  reportStatus?: string | null;
  endOfReportPeriodJobHasRun?: boolean | null;
  isDeleted?: boolean | null;
}

/**
 * Display text for a status. Takes a string because the API types the field as one; a value this build does
 * not know falls back to itself, so a cell shows something rather than nothing.
 */
export function reportStatusLabel(status: string | null | undefined): string {
  if (!status) {
    return NO_REPORT_STATUS_LABEL;
  }
  return REPORT_STATUS_DISPLAY[status as ReportStatus]?.label ?? status;
}

/** Badge classes for a status. A missing or unknown one gets the neutral badge. */
export function reportStatusBadgeClass(status: string | null | undefined): string {
  return REPORT_STATUS_DISPLAY[status as ReportStatus]?.class ?? 'report-status report-status-none';
}

/** Pending, and no longer waiting for a reporting period to end. */
export function isReportInProgress(report: ReportLifecycle): boolean {
  return report.reportStatus === ReportStatus.Pending && report.endOfReportPeriodJobHasRun === true;
}

/** Pending, and its end-of-period job has not run yet: a recurring report inside its reporting period. */
export function isReportAwaitingPeriodEnd(report: ReportLifecycle): boolean {
  return report.reportStatus === ReportStatus.Pending && !report.endOfReportPeriodJobHasRun;
}

/** Every patient reached a final status after the period closed. Failure is finished too. */
export function hasReportFinished(status: string | null | undefined): boolean {
  return status === ReportStatus.Completed
    || status === ReportStatus.CompletedNotSubmitted
    || status === ReportStatus.Failure;
}

/** Whether to say "Reporting period open" under a Pending status. A deleted report is no longer waiting. */
export function isReportingPeriodOpen(report: ReportLifecycle): boolean {
  return !report.isDeleted && isReportAwaitingPeriodEnd(report);
}

/** Only a report that is in progress, and not deleted, can be aborted. */
export function canAbortReport(report: ReportLifecycle): boolean {
  return !report.isDeleted && isReportInProgress(report);
}

/** A finished report, or one still waiting for its period to end, can be cleaned up with soft-delete. */
export function canCleanUpReport(report: ReportLifecycle): boolean {
  return !report.isDeleted && (hasReportFinished(report.reportStatus) || isReportAwaitingPeriodEnd(report));
}

/**
 * A soft-deleted report can be restored unless it was aborted: Canceled, or, for one aborted before Canceled
 * was stored, Pending with the flag true. Its work was stopped part way. Whatever can be cleaned up can
 * therefore be restored.
 */
export function canRestoreReport(report: ReportLifecycle): boolean {
  return !!report.isDeleted && (hasReportFinished(report.reportStatus) || isReportAwaitingPeriodEnd(report));
}

/** Why a soft-deleted report cannot be restored, or an empty string when it can. */
export function reportRestoreBlockedReason(report: ReportLifecycle): string {
  if (canRestoreReport(report)) {
    return '';
  }
  return report.reportStatus ? RESTORE_BLOCKED_REASON : RESTORE_NO_STATUS_REASON;
}

/**
 * Only a finished report can be rerun. A deleted one is not excluded here: the listings keep its Rerun
 * control on the row, disabled.
 */
export function canRerunReport(report: ReportLifecycle): boolean {
  return hasReportFinished(report.reportStatus);
}

/**
 * Whether the report's files can be downloaded as the finished report.
 *
 * The status alone is not enough: it turns Completed as soon as the last patient is final, before the
 * manifest is written. The completed date is stamped only once the report's files are whole. A Failure report
 * never gets a manifest, so it has nothing to download.
 */
export function canDownloadReport(report: { reportStatus?: string | null; completedDate?: string | null }): boolean {
  return (report.reportStatus === ReportStatus.Completed || report.reportStatus === ReportStatus.CompletedNotSubmitted)
    && !!report.completedDate;
}
