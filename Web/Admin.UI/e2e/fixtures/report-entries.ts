import { IPagedReportEntry, IReportEntry } from '../../src/app/interfaces/report/report-entry.interface';
import { PatientReportingStatus } from '../../src/app/interfaces/report/patient-reporting-status';
import { reportSchedules } from './report-summaries';

const report = reportSchedules[0];

/**
 * One patient of the first fixture report. The Reporting Status is sent by name; the two older statuses
 * are still sent, as numbers, and are no longer shown. Leave the status out for a patient from before
 * the Reporting Status existed.
 */
export function reportEntry(patientId: string,
                            patientReportingStatus?: PatientReportingStatus | null,
                            changes: Partial<IReportEntry> = {}): IReportEntry {
  return {
    id: `entry-${patientId}`,
    createDate: new Date('2026-06-01T00:00:00Z'),
    facilityId: report.facilityId,
    reportScheduleId: report.id,
    patientId,
    reportingStatus: 2,
    submissionStatus: 0,
    patientReportingStatus,
    aggregateReportUri: '',
    aggregateReportBlobName: '',
    measureReports: [],
    ...changes,
  };
}

/** A patient that failed, with the error the failing service reported. */
export function failedReportEntry(patientId: string, errorMessage: string | null): IReportEntry {
  return reportEntry(patientId, PatientReportingStatus.Failed, {
    errorMessage,
    patientReportingStatusUpdatedOn: '2026-06-02T08:30:00Z',
  });
}

/** Served 1-based, as the API does. totalCount can exceed the records, for a list longer than a page. */
export function pagedReportEntries(records: IReportEntry[], totalCount = records.length): IPagedReportEntry {
  return {
    records,
    metadata: { pageSize: 10, pageNumber: 1, totalCount, totalPages: Math.max(1, Math.ceil(totalCount / 10)) },
  };
}
