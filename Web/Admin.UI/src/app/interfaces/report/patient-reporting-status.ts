/**
 * Where a patient stands in a report's lifecycle, as the Report service serializes it: by name.
 *
 * This is the single status that replaces the older pair on a report entry (reportingStatus and
 * submissionStatus, both numbers). Mirrors PatientReportingStatus in
 * DotNet/Shared/Application/Enums/Reporting; a value added there needs a row in the map below.
 */
export enum PatientReportingStatus {
  PatientIdentified = 'PatientIdentified',
  InitialAcquisition = 'InitialAcquisition',
  InitialNormalization = 'InitialNormalization',
  InitialEvaluation = 'InitialEvaluation',
  SupplementalAcquisition = 'SupplementalAcquisition',
  SupplementalNormalization = 'SupplementalNormalization',
  SupplementalEvaluation = 'SupplementalEvaluation',
  Validation = 'Validation',
  Submission = 'Submission',
  Submitted = 'Submitted',
  Failed = 'Failed',
  NotReportable = 'NotReportable',
  NotSubmitted = 'NotSubmitted'
}

/**
 * What a status means at a glance, which decides its badge colour: yellow while the patient is still
 * being worked on, green once submitted, red when it failed. The two other ways a patient can finish
 * are neither a success nor a failure, so they stay neutral.
 */
export type PatientReportingStatusTone = 'in-progress' | 'success' | 'failure' | 'neutral';

export interface PatientReportingStatusDisplay {
  /** The text shown in the grid, the filter and the chart. */
  label: string;
  tone: PatientReportingStatusTone;
  /** The slice colour in the chart. Stages share a tone but not a slice colour, or they could not be told apart. */
  chartColor: string;
}

/**
 * Typed as a complete Record so adding a status fails the build until it is given its text and colours,
 * rather than silently rendering its raw value.
 */
const PATIENT_REPORTING_STATUS_DISPLAY: Record<PatientReportingStatus, PatientReportingStatusDisplay> = {
  [PatientReportingStatus.PatientIdentified]: { label: 'Patient Identified', tone: 'in-progress', chartColor: '#fde68a' },
  [PatientReportingStatus.InitialAcquisition]: { label: 'Initial Acquisition', tone: 'in-progress', chartColor: '#fcd34d' },
  [PatientReportingStatus.InitialNormalization]: { label: 'Initial Normalization', tone: 'in-progress', chartColor: '#fbbf24' },
  [PatientReportingStatus.InitialEvaluation]: { label: 'Initial Evaluation', tone: 'in-progress', chartColor: '#f59e0b' },
  [PatientReportingStatus.SupplementalAcquisition]: { label: 'Supplemental Acquisition', tone: 'in-progress', chartColor: '#ff9800' },
  [PatientReportingStatus.SupplementalNormalization]: { label: 'Supplemental Normalization', tone: 'in-progress', chartColor: '#f97316' },
  [PatientReportingStatus.SupplementalEvaluation]: { label: 'Supplemental Evaluation', tone: 'in-progress', chartColor: '#d97706' },
  [PatientReportingStatus.Validation]: { label: 'Validation', tone: 'in-progress', chartColor: '#b45309' },
  [PatientReportingStatus.Submission]: { label: 'Submission', tone: 'in-progress', chartColor: '#92400e' },
  [PatientReportingStatus.Submitted]: { label: 'Submitted', tone: 'success', chartColor: '#2ca02c' },
  [PatientReportingStatus.Failed]: { label: 'Failed', tone: 'failure', chartColor: '#d62728' },
  [PatientReportingStatus.NotReportable]: { label: 'Not Reportable', tone: 'neutral', chartColor: '#9e9e9e' },
  [PatientReportingStatus.NotSubmitted]: { label: 'Not Submitted', tone: 'neutral', chartColor: '#7e57c2' }
};

/** Shown for a patient that has no status yet: one from before the status existed, until it is filled in. */
export const NO_PATIENT_REPORTING_STATUS_LABEL = 'Not recorded';

/** The class every badge carries; the tone is added to it. Defined in styles/patient-reporting-status.scss. */
const BADGE_CLASS = 'patient-reporting-status';

/** Filter options, in lifecycle order. */
export const PATIENT_REPORTING_STATUS_OPTIONS: PatientReportingStatus[] =
  Object.keys(PATIENT_REPORTING_STATUS_DISPLAY) as PatientReportingStatus[];

/** Chart colours, keyed by the label the chart is given. */
export const PATIENT_REPORTING_STATUS_CHART_COLORS: Record<string, string> = Object.fromEntries(
  Object.values(PATIENT_REPORTING_STATUS_DISPLAY).map(display => [display.label, display.chartColor])
);

// Own keys only: a plain lookup would also answer for names every object inherits, such as "constructor".
function display(status: string | null | undefined): PatientReportingStatusDisplay | undefined {
  return status != null && Object.prototype.hasOwnProperty.call(PATIENT_REPORTING_STATUS_DISPLAY, status)
    ? PATIENT_REPORTING_STATUS_DISPLAY[status as PatientReportingStatus]
    : undefined;
}

/**
 * Display text for a status. Takes a string because the API sends the name; a value this build does
 * not know falls back to itself so the cell shows something, and a missing one says so.
 */
export function patientReportingStatusLabel(status: string | null | undefined): string {
  return display(status)?.label ?? (status || NO_PATIENT_REPORTING_STATUS_LABEL);
}

/** Badge classes for a status. A missing or unknown one gets the neutral badge. */
export function patientReportingStatusBadgeClass(status: string | null | undefined): string {
  return `${BADGE_CLASS} ${BADGE_CLASS}-${display(status)?.tone ?? 'neutral'}`;
}

/**
 * Whether one patient's files can be downloaded: the patient was submitted, or finished in a report whose
 * submission was skipped. The Submission service applies the same rule (ReportStatusRules in DotNet/Shared).
 */
export function canDownloadPatientFiles(status: string | null | undefined): boolean {
  return status === PatientReportingStatus.Submitted || status === PatientReportingStatus.NotSubmitted;
}

/** True when the patient failed and has not been resolved. */
export function isFailedPatientReportingStatus(status: string | null | undefined): boolean {
  return status === PatientReportingStatus.Failed;
}

/** The status a chart slice stands for, found by its label, or null when the label is not a status. */
export function patientReportingStatusFromLabel(label: string): PatientReportingStatus | null {
  return PATIENT_REPORTING_STATUS_OPTIONS.find(status => PATIENT_REPORTING_STATUS_DISPLAY[status].label === label) ?? null;
}

/** The status a query parameter names, or null when it names none. */
export function toPatientReportingStatus(value: string | null | undefined): PatientReportingStatus | null {
  return display(value) ? (value as PatientReportingStatus) : null;
}
