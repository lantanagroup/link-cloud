/**
 * The older status of a report schedule, as the Report service still serializes it next to the report's
 * lifecycle status.
 *
 * The report listings and the report page no longer read it: they show and decide by ReportStatus, in
 * interfaces/report/report-status.ts. It is kept only for the prequalification report, whose counts endpoint
 * still returns it.
 */
export enum ScheduleStatus {
  New = 'New',
  Scheduled = 'Scheduled',
  EndOfPeriod = 'EndOfPeriod',
  Submitted = 'Submitted',
  /**
   * Terminal, like Submitted: the report finished all of its work but was requested with
   * bypassSubmission, so nothing was published to the external container.
   */
  CompletedNotSubmitted = 'CompletedNotSubmitted'
}
