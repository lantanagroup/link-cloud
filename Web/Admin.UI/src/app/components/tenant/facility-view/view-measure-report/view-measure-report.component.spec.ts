import { of } from 'rxjs';
import { MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';

import { ViewMeasureReportComponent } from './view-measure-report.component';
import { IReportEntry } from '../../../../interfaces/report/report-entry.interface';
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
    return component;
  }

  beforeEach(() => {
    files = jasmine.createSpyObj<FileDownloadService>('FileDownloadService', ['downloadFileFromJson', 'downloadFileFromBlob']);
    files.downloadFileFromJson.and.returnValue(of(undefined) as never);
    files.downloadFileFromBlob.and.returnValue(of(undefined) as never);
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

    component.downloadReportEntryFiles();

    expect(files.downloadFileFromBlob).toHaveBeenCalledOnceWith(
      '/api/submission/entries/entry-1/files',
      'patient-1.zip'
    );
  });

  ['Scrubbed', 'PendingDeletion'].forEach(status => {
    it(`blocks report entry file downloads when retention status is ${status}`, () => {
      const component = create(status);

      component.downloadReportEntryFiles();

      expect(files.downloadFileFromBlob).not.toHaveBeenCalled();
    });
  });
});
