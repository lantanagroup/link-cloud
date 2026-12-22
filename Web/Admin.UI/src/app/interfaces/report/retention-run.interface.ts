import { IPaginationMetadata } from '../pagination-metadata.interface';

/** What started a retention run, as the Report service serializes it. */
export type RetentionInitiatedBy = 'Scheduled' | 'Manual' | 'SingleReport';

/** The status of a run, of one of its cleanups, or of one service's answers. */
export type RetentionRunStatus = 'InProgress' | 'Completed' | 'Partial' | 'Failed';

/** One retention run in the cleanup history. */
export interface IRetentionRun {
  runId: string;
  initiatedBy: RetentionInitiatedBy;
  initiatedByUserName: string;
  /** An ISO-8601 duration in months or days. Null for a single-report run, which no window selected. */
  window: string | null;
  cutoffDateTime: string;
  /** Can be Partial or Failed while other services still work; isActive says whether the run is over. */
  status: RetentionRunStatus;
  isActive: boolean;
  startedDateTime: string;
  /** Null unless every cleanup in the run completed, so also for a run that ended with a failure. */
  completedDateTime: string | null;
  reportCount: number;
}

/** One retention run with its cleanups and what each service answered. */
export interface IRetentionRunDetail extends IRetentionRun {
  cleanups: IRetentionRunCleanup[];
}

/** One of the cleanups a run was split into. */
export interface IRetentionRunCleanup {
  retentionCleanupId: string;
  status: RetentionRunStatus;
  /** Whether a service that is still expected to answer has yet to reply. */
  isActive: boolean;
  /** Why the cleanup failed without asking any service. Null otherwise. */
  failureReason: string | null;
  initiatedDateTime: string;
  completedDateTime: string | null;
  reportCount: number;
  /** Empty when no service was asked. */
  services: IRetentionRunService[];
}

/** What one service answered for a cleanup. */
export interface IRetentionRunService {
  serviceName: string;
  /** Whether the service answers once for each report or once for the whole cleanup. */
  scope: 'Report' | 'Cutoff';
  status: RetentionRunStatus;
  /** False with a pending result when the service is no longer expected to answer. */
  isActive: boolean;
  pendingCount: number;
  completedCount: number;
  failedCount: number;
  recordsAffected: number;
  /** Null while a result is pending. */
  completedDateTime: string | null;
  failures: IRetentionRunFailure[];
}

/** One result a service could not complete. */
export interface IRetentionRunFailure {
  /** Null, like facilityId, when the service answers once for the whole cleanup. */
  reportScheduleId: string | null;
  facilityId: string | null;
  errorMessage: string | null;
}

/** The configured retention window and the limits on a requested one. */
export interface IRetentionSettings {
  /** An ISO-8601 duration in months or days. Null when the configured value is invalid, and then no run can start. */
  window: string | null;
  maxMonths: number;
  maxDays: number;
}

/** What a request for a cleanup started. */
export interface IRetentionRunStarted {
  /** Null when no report was eligible, because nothing was recorded. */
  runId: string | null;
  window: string;
  cutoffDateTime: string;
  cleanupCount: number;
  reportCount: number;
  skippedReportCount: number;
}

/** The run that refused a request, from the body of a 409. */
export interface IRetentionRunConflict {
  activeRunId: string;
  activeRunStartedDateTime: string;
}

export interface IPagedRetentionRuns {
  records: IRetentionRun[];
  metadata: IPaginationMetadata;
}
