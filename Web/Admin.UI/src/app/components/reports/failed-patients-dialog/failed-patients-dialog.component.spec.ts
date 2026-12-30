import { MatDialogRef } from '@angular/material/dialog';
import { Subject, of, throwError } from 'rxjs';

import { IPagedReportEntry, IReportEntry } from '../../../interfaces/report/report-entry.interface';
import { PatientReportingStatus } from '../../../interfaces/report/patient-reporting-status';
import { ErrorHandlingService } from '../../../services/error-handling.service';
import { ReportService } from '../../../services/gateway/report/report.service';
import {
  FAILED_PATIENTS_DIALOG_TITLE_ID,
  FAILED_PATIENTS_PAGE_SIZE,
  FailedPatientsDialogComponent,
  FailedPatientsDialogData,
  failedPatientsDialogConfig
} from './failed-patients-dialog.component';

/**
 * Why a report's patients failed (LEGLINK-1236).
 *
 * Built without TestBed: the constructor is pure parameter assignment.
 */
describe('FailedPatientsDialogComponent', () => {
  const failed = (patientId: string, errorMessage: string | null = 'Query failed'): IReportEntry => ({
    id: `entry-${patientId}`,
    patientId,
    patientReportingStatus: PatientReportingStatus.Failed,
    errorMessage
  } as IReportEntry);

  const page = (records: IReportEntry[], totalCount = records.length): IPagedReportEntry => ({
    records,
    metadata: { pageSize: FAILED_PATIENTS_PAGE_SIZE, pageNumber: 1, totalCount, totalPages: 1 }
  });

  let reportService: jasmine.SpyObj<ReportService>;
  let errorHandlingService: jasmine.SpyObj<ErrorHandlingService>;
  let dialogRef: jasmine.SpyObj<MatDialogRef<FailedPatientsDialogComponent>>;

  function create(data: Partial<FailedPatientsDialogData> = {}): FailedPatientsDialogComponent {
    return new FailedPatientsDialogComponent(
      dialogRef,
      { facilityId: 'facility-1', reportId: 'report-1', ...data },
      reportService,
      errorHandlingService);
  }

  beforeEach(() => {
    reportService = jasmine.createSpyObj<ReportService>('ReportService', ['searchReportEntries']);
    errorHandlingService = jasmine.createSpyObj<ErrorHandlingService>('ErrorHandlingService', ['formatError']);
    errorHandlingService.formatError.and.returnValue('Error: the service is down');
    dialogRef = jasmine.createSpyObj<MatDialogRef<FailedPatientsDialogComponent>>('MatDialogRef', ['close']);
  });

  describe('opened for a report', () => {
    it('asks for that report\'s failed patients only, one page of them', () => {
      reportService.searchReportEntries.and.returnValue(of(page([])));

      create().ngOnInit();

      expect(reportService.searchReportEntries).toHaveBeenCalledOnceWith(
        'facility-1', undefined, 'report-1', [PatientReportingStatus.Failed], undefined,
        'PatientId', 'ascending', FAILED_PATIENTS_PAGE_SIZE, 1);
    });

    it('shows each failed patient with the error it was given', () => {
      reportService.searchReportEntries.and.returnValue(of(page([failed('a', 'Timed out'), failed('b', 'No token')])));
      const component = create();

      component.ngOnInit();

      expect(component.title).toBe('Critical Reporting Issues');
      expect(component.loading).toBeFalse();
      expect(component.entries.map(e => [e.patientId, e.errorMessage])).toEqual([['a', 'Timed out'], ['b', 'No token']]);
      expect(component.totalCount).toBe(2);
    });

    it('keeps the real total when more patients failed than one page holds', () => {
      reportService.searchReportEntries.and.returnValue(of(page([failed('a')], 400)));
      const component = create();

      component.ngOnInit();

      expect(component.entries.length).toBe(1);
      expect(component.totalCount).toBe(400);
    });

    it('is loading until the patients arrive', () => {
      const pending = new Subject<IPagedReportEntry>();
      reportService.searchReportEntries.and.returnValue(pending.asObservable());
      const component = create();

      component.ngOnInit();
      expect(component.loading).toBeTrue();

      pending.next(page([failed('a')]));
      expect(component.loading).toBeFalse();
    });

    it('says the patients could not be loaded, and loads them on retry', () => {
      reportService.searchReportEntries.and.returnValues(
        throwError(() => new Error('down')),
        of(page([failed('a')])));
      const component = create();

      component.ngOnInit();
      expect(component.loadError).toBe('Error: the service is down');
      expect(component.loading).toBeFalse();
      expect(component.entries).toEqual([]);

      component.load();
      expect(component.loadError).toBe('');
      expect(component.entries.map(e => e.patientId)).toEqual(['a']);
    });

    it('stops waiting for the patients when it is closed first', () => {
      const pending = new Subject<IPagedReportEntry>();
      reportService.searchReportEntries.and.returnValue(pending.asObservable());
      const component = create();

      component.ngOnInit();
      component.ngOnDestroy();

      expect(pending.observed).toBeFalse();
    });
  });

  describe('opened for one patient', () => {
    it('shows the patient it was given without asking the server again', () => {
      const entry = failed('patient-9', 'Evaluation failed');
      const component = create({ entry });

      component.ngOnInit();

      expect(reportService.searchReportEntries).not.toHaveBeenCalled();
      expect(component.title).toBe('Patient Reporting Failure');
      expect(component.entries).toEqual([entry]);
      expect(component.totalCount).toBe(1);
    });
  });

  it('opens the report on its failed patients', () => {
    expect(create().reportQueryParams).toEqual({ reportingStatus: PatientReportingStatus.Failed });
  });

  it('closes', () => {
    create().close();

    expect(dialogRef.close).toHaveBeenCalledTimes(1);
  });

  it('is opened as a Link dialog carrying its data', () => {
    const data: FailedPatientsDialogData = { facilityId: 'facility-1', reportId: 'report-1', linkToReport: true };

    const config = failedPatientsDialogConfig(data);

    expect(config.data).toBe(data);
    expect(config.panelClass).toBe('link-dialog-container');
  });

  // The title is a plain element, so the dialog has a name only because its config points at the id the
  // component gives the title. The mocked report-view spec checks the name in a real dialog.
  it('is named by its title', () => {
    const config = failedPatientsDialogConfig({ facilityId: 'facility-1', reportId: 'report-1' });

    expect(config.ariaLabelledBy).toBe(FAILED_PATIENTS_DIALOG_TITLE_ID);
    expect(create().titleId).toBe(FAILED_PATIENTS_DIALOG_TITLE_ID);
  });
});
