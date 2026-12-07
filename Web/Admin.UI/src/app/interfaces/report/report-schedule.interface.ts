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
  status: string;
  isDeleted?: boolean;
  censusCount: number;
  initialPopulationCount: number;
  /** When the report became stuck, as an ISO-8601 date, or null/absent when it is not stuck. Filled by the list only. */
  stuckSince?: string | null;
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
