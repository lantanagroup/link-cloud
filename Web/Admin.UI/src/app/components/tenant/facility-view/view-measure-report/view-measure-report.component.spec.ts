import { of } from 'rxjs';
import { MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';

import { ViewMeasureReportComponent } from './view-measure-report.component';
import { IReportEntry, SubmissionStatus } from '../../../../interfaces/report/report-entry.interface';
import { PatientReportingStatus } from '../../../../interfaces/report/patient-reporting-status';
import { FileDownloadService } from '../../../core/file-downlaod/file-download.service';
import { AppConfigService } from '../../../../services/app-config.service';

/**
 * The evaluation input is the patient's clinical data, so its download goes once the report's clinical
 * data is pending deletion or has been removed (LEGLINK-1216).
 *
 * Built without TestBed: the constructor is pure parameter assignment.
 */
describe('ViewMeasureReportComponent evaluation input download', () => {
  let files: jasmine.SpyObj<FileDownloadService>;

  function create(retentionStatus?: string | null): ViewMeasureReportComponent {
    const component = new ViewMeasureReportComponent(
      {} as MatDialogRef<ViewMeasureReportComponent>,
      {
        dialogTitle: 'Measure Report Details',
        facilityId: 'facility-1',
        measureReport: { reportScheduleId: 'report-1', patientId: 'patient-1', measureReports: [] } as unknown as IReportEntry,
        retentionStatus
      },
      files,
      { config: { baseApiUrl: '/api' } } as AppConfigService,
      {} as MatSnackBar);
    component.facilityId = 'facility-1';
    component.measureReport = component.data.measureReport;
    // The older submission status, which no longer decides anything here.
    component.measureReport.submissionStatus = SubmissionStatus.Submitted;
    component.measureReport.patientReportingStatus = PatientReportingStatus.Submitted;
    return component;
  }

  beforeEach(() => {
    files = jasmine.createSpyObj<FileDownloadService>('FileDownloadService', ['downloadFileFromJson']);
    files.downloadFileFromJson.and.returnValue(of(undefined) as never);
  });

  [undefined, null, 'None'].forEach(status => {
    it(`downloads when the report's retention status is ${JSON.stringify(status)}`, () => {
      const component = create(status);

      expect(component.downloadBlockedReason).toBe('');
      component.downloadReport();

      expect(files.downloadFileFromJson).toHaveBeenCalledOnceWith('/api/measureeval/patient/facility-1/report-1/patient-1');
    });
  });

  ['Scrubbed', 'PendingDeletion'].forEach(status => {
    it(`refuses and says why when the report's retention status is ${status}`, () => {
      const component = create(status);

      expect(component.downloadBlockedReason).toContain("this report's clinical data");
      component.downloadReport();

      expect(files.downloadFileFromJson).not.toHaveBeenCalled();
    });
  });

  it('downloads the report entry files as a ZIP', () => {
    const component = create('None');
    component.measureReport.id = 'entry-1';

    expect(component.patientBundleUrl).toBe(
      '/api/submission/entries/entry-1/files'
    );
  });

  ['Scrubbed', 'PendingDeletion'].forEach(status => {
    it(`blocks report entry file downloads when retention status is ${status}`, () => {
      const component = create(status);

      expect(component.patientBundleUrl).toBeNull();
    });
  });

  // LEGLINK-1236: the dialog shows the one Reporting Status, and the bundle download goes by it too, as the
  // Submission service does. A patient from before the Reporting Status existed has none until it is
  // backfilled, and nothing is assumed about it, whatever its older submission status says.
  it('shows a patient with no Reporting Status as not recorded, and does not offer its bundle', () => {
    const component = create('None');
    component.measureReport.id = 'entry-1';
    component.measureReport.patientReportingStatus = null;

    expect(component.reportingStatusLabel(component.measureReport.patientReportingStatus)).toBe('Not recorded');
    expect(component.isFailedReportingStatus(component.measureReport.patientReportingStatus)).toBeFalse();
    expect(component.patientBundleBlockedReason).toBe('Unavailable: this report entry has not completed.');
    expect(component.patientBundleUrl).toBeNull();
  });

  Object.values(PatientReportingStatus).forEach(status => {
    const offered = status === PatientReportingStatus.Submitted || status === PatientReportingStatus.NotSubmitted;

    it(`${offered ? 'offers' : 'does not offer'} the bundle of a patient that is ${status}`, () => {
      const component = create('None');
      component.measureReport.id = 'entry-1';
      component.measureReport.patientReportingStatus = status;

      expect(component.patientBundleUrl).toBe(offered ? '/api/submission/entries/entry-1/files' : null);
    });
  });

  it('shows a failed patient as Failed, in the failure colour', () => {
    const component = create('None');
    component.measureReport.patientReportingStatus = PatientReportingStatus.Failed;

    expect(component.reportingStatusLabel(component.measureReport.patientReportingStatus)).toBe('Failed');
    expect(component.reportingStatusBadgeClass(component.measureReport.patientReportingStatus))
      .toContain('patient-reporting-status-failure');
    expect(component.isFailedReportingStatus(component.measureReport.patientReportingStatus)).toBeTrue();
  });
});
