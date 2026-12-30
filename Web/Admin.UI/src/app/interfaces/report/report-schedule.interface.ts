export interface IReportSchedule {
  id: string;
  createDate: Date;
  modifyDate?: Date;
  facilityId: string;
  reportStartDate: Date;
  reportEndDate: Date;
  submitReportDateTime?: Date;
  enableSubmission: boolean;
  endOfReportPeriodJobHasRun: boolean;
  reportTypes: string[];
  adHocType?: string;
  frequency: string;
  payloadRootUri?: string;
  /**
   * The report's lifecycle status: Pending, Completed, CompletedNotSubmitted, Failure or Canceled. A deleted
   * report keeps the status it had reached. Null or absent for a report created before the status existed.
   * See interfaces/report/report-status.ts, which also says what can be done with a report in each one.
   */
  reportStatus?: string | null;
  /** When the report's files became whole, as an ISO-8601 date. A Completed report downloads only once it is set. */
  completedDate?: string | null;
  isDeleted?: boolean;
  censusCount: number;
  initialPopulationCount: number;
  /** When the report became stuck, as an ISO-8601 date, or null/absent when it is not stuck. Filled by the list only. */
  stuckSince?: string | null;
  /**
   * How many of the report's patients have a Failed Reporting Status. Filled by the list only: null or
   * absent means "not counted", never "none".
   */
  failedPatientCount?: number | null;
  /**
   * Where the report stands in data retention: None, PendingDeletion or Scrubbed. Absent from a Report
   * service that predates the field. See interfaces/report/retention-status.ts.
   */
  retentionStatus?: string | null;
}

export interface IPagedReportSchedule {
  records: IReportSchedule[];
  metadata: {
    pageSize: number;
    pageNumber: number;
    totalCount: number;
    totalPages: number;
  };
}
