/**
 * Where a report stands in data retention, as the Report service serializes it.
 *
 * A report that is pending deletion or scrubbed keeps its row, its status and its history. Only its
 * clinical data is going or gone, so nothing here may read as "the report was deleted".
 */
export enum ReportRetentionStatus {
  /** The report has never been part of a retention cleanup. */
  None = 'None',
  /** The report is in a cleanup that has not finished, or that partly failed. */
  PendingDeletion = 'PendingDeletion',
  /** Every participant has deleted the report's clinical data. */
  Scrubbed = 'Scrubbed'
}

export interface RetentionStatusDisplay {
  /** Short text for the badge beside the report's status. */
  label: string;
  /** The badge class, defined in styles/schedule-status.scss. */
  class: string;
  /** The sentence shown on the report itself and on its pre-qualification screens. */
  message: string;
  /** Why a download of the report's clinical data is unavailable. */
  downloadBlockedReason: string;
  /** Why the report cannot be rerun. */
  rerunBlockedReason: string;
}

const KEPT = 'The report and its history are kept.';

/**
 * Typed as a complete Record over the two blocking statuses, so adding one fails the build until it
 * is given its text rather than silently showing nothing.
 */
const RETENTION_STATUS_DISPLAY: Record<
  ReportRetentionStatus.PendingDeletion | ReportRetentionStatus.Scrubbed,
  RetentionStatusDisplay
> = {
  [ReportRetentionStatus.PendingDeletion]: {
    label: 'Clinical data pending deletion',
    class: 'retention-status-pendingDeletion',
    message: `This report's clinical data is pending deletion and can no longer be downloaded. ${KEPT}`,
    downloadBlockedReason: "Unavailable: this report's clinical data is pending deletion.",
    rerunBlockedReason: "This report cannot be rerun: its clinical data is pending deletion."
  },
  [ReportRetentionStatus.Scrubbed]: {
    label: 'Clinical data removed',
    class: 'retention-status-scrubbed',
    message: `This report's clinical data has been removed under the data retention policy. ${KEPT}`,
    downloadBlockedReason: "Unavailable: this report's clinical data has been removed.",
    rerunBlockedReason: "This report cannot be rerun: its clinical data has been removed."
  }
};

/**
 * How to show a report's retention status, or undefined when there is nothing to show.
 *
 * Takes a string because the API types the field as one. A missing or unrecognised value shows nothing:
 * a Report service that predates the field does not send it.
 */
export function retentionStatusDisplay(status: string | null | undefined): RetentionStatusDisplay | undefined {
  return RETENTION_STATUS_DISPLAY[status as ReportRetentionStatus.PendingDeletion | ReportRetentionStatus.Scrubbed];
}

/** True once the report's clinical data may no longer be downloaded and the report may not be rerun. */
export function isClinicalDataUnavailable(status: string | null | undefined): boolean {
  return retentionStatusDisplay(status) !== undefined;
}

/** Badge text, or an empty string when there is no badge. */
export function retentionStatusLabel(status: string | null | undefined): string {
  return retentionStatusDisplay(status)?.label ?? '';
}

/** Badge class, or an empty string when there is no badge. */
export function retentionStatusBadgeClass(status: string | null | undefined): string {
  return retentionStatusDisplay(status)?.class ?? '';
}

/** The sentence explaining what happened to the report's clinical data, or an empty string. */
export function retentionStatusMessage(status: string | null | undefined): string {
  return retentionStatusDisplay(status)?.message ?? '';
}

/** Why a download is unavailable, or an empty string when it is available. */
export function downloadBlockedReason(status: string | null | undefined): string {
  return retentionStatusDisplay(status)?.downloadBlockedReason ?? '';
}

/** Why the report cannot be rerun, or an empty string when it can. */
export function rerunBlockedReason(status: string | null | undefined): string {
  return retentionStatusDisplay(status)?.rerunBlockedReason ?? '';
}
