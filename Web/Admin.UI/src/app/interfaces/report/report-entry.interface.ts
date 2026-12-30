import { PatientReportingStatus } from './patient-reporting-status';

export interface IReportEntry {
  id: string;
  createDate: Date;
  modifyDate?: Date;
  facilityId: string;
  reportScheduleId: string;
  patientId: string;
  /** Superseded by patientReportingStatus and no longer shown. Still sent, as a number. */
  reportingStatus: ReportingStatus;
  /** Superseded by patientReportingStatus and no longer shown. The patient bundle download still reads it. */
  submissionStatus?: SubmissionStatus;
  /**
   * Where the patient stands in the report's lifecycle, sent by name. Null or absent for a patient
   * from before the status existed, until it is filled in.
   */
  patientReportingStatus?: PatientReportingStatus | null;
  /** When the status last changed. */
  patientReportingStatusUpdatedOn?: string | null;
  /** Why the patient failed, as the failing service reported it. Only a Failed patient has one. */
  errorMessage?: string | null;
  /** Whether the patient passed validation. Null or absent until validation has run. */
  validationPassed?: boolean | null;
  /** How many validation messages the patient produced, of every kind. Null or absent until validation has run. */
  validationMessageCount?: number | null;
  submitReportDateTime?: Date;
  aggregateReportUri: string;
  aggregateReportBlobName: string;
  measureReports: IEvaluatedMeasureReport[];
}

export interface IEvaluatedMeasureReport {
  measureReportId: string;
  status: MeasureReportStatus;
  reportType: string;
  measureReportUri: string;
  measureReportFileName: string;
  resourceCount: Record<string, number>;
}

export interface IPagedReportEntry {
  records: IReportEntry[];
  metadata: {
    pageSize: number;
    pageNumber: number;
    totalCount: number;
    totalPages: number;
  };
}

export interface IReportEntrySummary {
  reportTypeCounts: Record<string, number>;
  reportingStatusCounts: Record<string, number>;
  submissionStatusCounts: Record<string, number>;
  /**
   * Patients per Reporting Status, keyed by the status name. A patient with no status is in none of
   * them. Absent from a Report service that predates the status.
   */
  patientReportingStatusCounts?: Record<string, number>;
}

export enum ReportingStatus {
  PatientIdentified,
  NotReportable,
  PendingValidation,
  PassedValidation,
  FailedValidation,
}

export enum SubmissionStatus {
  PendingValidation,
  Submitting,
  Submitted,
  FailedSubmission,
  NotEligable,
  // Terminal: the patient was evaluated and validated normally, but its report was
  // requested with bypassSubmission so the payload was never submitted.
  NotSubmitted,
}

export enum MeasureReportStatus {
  EntryCreated,
  NotReportable,
  ReadyForValidation,
}
