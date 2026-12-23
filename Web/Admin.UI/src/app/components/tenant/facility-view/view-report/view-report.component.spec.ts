import { Subject, of, throwError } from 'rxjs';
import { MatDialog } from '@angular/material/dialog';
import { FacilityViewService } from '../facility-view.service';
import { IPagedReportEntry, IReportEntry } from '../../../../interfaces/report/report-entry.interface';
import { IReportSchedule } from '../../../../interfaces/report/report-schedule.interface';
import { ViewReportComponent } from './view-report.component';
import { SubmissionStatus } from '../../../../interfaces/report/report-entry.interface';
import { AcquisitionLogService } from '../../acquisition-log/acquisition-log.service';
import { LoadingService } from '../../../../services/loading.service';
import { ErrorHandlingService } from '../../../../services/error-handling.service';
import { ReportService } from '../../../../services/gateway/report/report.service';
import {
  IDataAcquisitionLogStatistics
} from '../../../../interfaces/data-acquisition/data-acquisition-log-statistics.interface';

/**
 * Covers the submission-status presentation mapping only.
 *
 * Built without TestBed on purpose. The constructor is pure parameter assignment and these
 * are pure functions, so instantiating directly keeps the spec independent of the nine
 * services the component injects — the DI setup that makes much of this suite fragile.
 */
describe('ViewReportComponent submission status presentation', () => {
  let component: ViewReportComponent;

  beforeEach(() => {
    component = new ViewReportComponent(
      null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
  });

  describe('NotSubmitted', () => {
    it('uses its own badge class rather than the pending one', () => {
      expect(component.getSubmissionStatusClass(SubmissionStatus.NotSubmitted))
        .toBe('status-not-submitted');
    });

    it('reads as a deliberate outcome, not a failure', () => {
      expect(component.getSubmissionStatusText(SubmissionStatus.NotSubmitted))
        .toBe('Submission Skipped');
    });

    it('is not confused with a patient that was never eligible', () => {
      expect(component.getSubmissionStatusClass(SubmissionStatus.NotSubmitted))
        .not.toBe(component.getSubmissionStatusClass(SubmissionStatus.NotEligable));
      expect(component.getSubmissionStatusText(SubmissionStatus.NotSubmitted))
        .not.toBe(component.getSubmissionStatusText(SubmissionStatus.NotEligable));
    });
  });

  describe('every declared status', () => {
    // Spelled out so a new SubmissionStatus member cannot quietly fall through to the
    // default and render as "Pending" — which is what NotSubmitted did before it was mapped.
    const expected: Array<[SubmissionStatus, string, string]> = [
      [SubmissionStatus.PendingValidation, 'status-pending', 'Pending Validation'],
      [SubmissionStatus.Submitting, 'status-processing', 'Submitting'],
      [SubmissionStatus.Submitted, 'status-submitted', 'Submitted'],
      [SubmissionStatus.FailedSubmission, 'status-failed', 'Failed Submission'],
      [SubmissionStatus.NotEligable, 'status-not-reportable', 'Not Eligible'],
      [SubmissionStatus.NotSubmitted, 'status-not-submitted', 'Submission Skipped'],
    ];

    expected.forEach(([status, cssClass, label]) => {
      it(`maps ${SubmissionStatus[status]} to ${cssClass} / "${label}"`, () => {
        expect(component.getSubmissionStatusClass(status)).toBe(cssClass);
        expect(component.getSubmissionStatusText(status)).toBe(label);
      });
    });

    it('classifies every member of the enum', () => {
      const declared = Object.values(SubmissionStatus).filter(v => typeof v === 'number');
      expect(expected.length).toBe(declared.length);
    });
  });

  describe('donut chart colours', () => {
    // submissionStatusColors is keyed by the *label*, so renaming a label without moving its
    // key silently drops that slice's colour. That nearly shipped when NotSubmitted was
    // relabelled to "Submission Skipped".
    it('has a colour for every label the chart can be given', () => {
      const labels = [
        SubmissionStatus.PendingValidation,
        SubmissionStatus.Submitting,
        SubmissionStatus.Submitted,
        SubmissionStatus.FailedSubmission,
        SubmissionStatus.NotEligable,
        SubmissionStatus.NotSubmitted,
      ].map(s => component.getSubmissionStatusText(s));

      labels.forEach(label => {
        expect(component.submissionStatusColors[label])
          .withContext(`no colour registered for "${label}"`)
          .toBeDefined();
      });
    });
  });
});

describe('ViewReportComponent query analysis loading', () => {
  const statistics = { totalLogs: 3 } as IDataAcquisitionLogStatistics;

  let acquisitionLogService: jasmine.SpyObj<AcquisitionLogService>;
  let loadingService: jasmine.SpyObj<LoadingService>;
  let errorHandlingService: jasmine.SpyObj<ErrorHandlingService>;
  let component: ViewReportComponent;

  beforeEach(() => {
    acquisitionLogService = jasmine.createSpyObj<AcquisitionLogService>(
      'AcquisitionLogService', ['getAcquisitionLogStatistics']);
    loadingService = jasmine.createSpyObj<LoadingService>('LoadingService', ['show', 'hide']);
    errorHandlingService = jasmine.createSpyObj<ErrorHandlingService>('ErrorHandlingService', ['formatError']);
    errorHandlingService.formatError.and.returnValue('Bad Gateway (502): Trace ID: abc');
    component = new ViewReportComponent(
      null!, null!, null!, null!, null!, acquisitionLogService, loadingService, null!, null!, errorHandlingService);
  });

  it('shows the statistics and no error when the request succeeds', () => {
    acquisitionLogService.getAcquisitionLogStatistics.and.returnValue(of(statistics));

    component.onViewQueryAnalysis();

    expect(component.dataAcquisitionLogStatistics).toBe(statistics);
    expect(component.queryAnalysisLoadFailed).toBeFalse();
    expect(loadingService.hide).toHaveBeenCalled();
  });

  it('flags the failure and drops earlier statistics when the request fails', () => {
    component.dataAcquisitionLogStatistics = statistics;
    acquisitionLogService.getAcquisitionLogStatistics.and.returnValue(
      throwError(() => new Error('timeout')));
    spyOn(console, 'error');

    component.onViewQueryAnalysis();

    expect(component.queryAnalysisLoadFailed).toBeTrue();
    expect(component.queryAnalysisErrorDetail).toBe('Bad Gateway (502): Trace ID: abc');
    expect(component.dataAcquisitionLogStatistics).toBeUndefined();
    expect(loadingService.hide).toHaveBeenCalled();
  });

  it('clears the failure when a retry succeeds', () => {
    acquisitionLogService.getAcquisitionLogStatistics.and.returnValues(
      throwError(() => new Error('timeout')),
      of(statistics));
    spyOn(console, 'error');

    component.onViewQueryAnalysis();
    component.onViewQueryAnalysis();

    expect(component.queryAnalysisLoadFailed).toBeFalse();
    expect(component.queryAnalysisErrorDetail).toBe('');
    expect(component.dataAcquisitionLogStatistics).toBe(statistics);
  });

  it('ignores an earlier request that finishes after a newer one', () => {
    const earlier = new Subject<IDataAcquisitionLogStatistics>();
    acquisitionLogService.getAcquisitionLogStatistics.and.returnValues(
      earlier.asObservable(),
      of(statistics));
    spyOn(console, 'error');

    component.onViewQueryAnalysis();
    component.onViewQueryAnalysis();
    earlier.error(new Error('timeout'));

    expect(earlier.observed).toBeFalse();
    expect(component.queryAnalysisLoadFailed).toBeFalse();
    expect(component.dataAcquisitionLogStatistics).toBe(statistics);
  });
});

describe('ViewReportComponent report entry loading', () => {
  const page = (patientId: string): IPagedReportEntry => ({
    records: [{ patientId } as IReportEntry],
    metadata: { pageSize: 10, pageNumber: 1, totalCount: 1, totalPages: 1 },
  });

  let reportService: jasmine.SpyObj<ReportService>;
  let component: ViewReportComponent;

  beforeEach(() => {
    reportService = jasmine.createSpyObj<ReportService>('ReportService', ['searchReportEntries']);
    const loadingService = jasmine.createSpyObj<LoadingService>('LoadingService', ['show', 'hide']);
    component = new ViewReportComponent(
      null!, null!, null!, null!, null!, null!, loadingService, reportService, null!, null!);
  });

  it('ignores an earlier search that finishes after a newer one', () => {
    const earlier = new Subject<IPagedReportEntry>();
    reportService.searchReportEntries.and.returnValues(
      earlier.asObservable(),
      of(page('newer-patient')));

    component.onSortChange({ active: 'id', direction: 'asc' });
    component.onSortChange({ active: 'id', direction: 'desc' });
    earlier.next(page('older-patient'));

    expect(earlier.observed).toBeFalse();
    expect(component.dataSource.data.map(e => e.patientId)).toEqual(['newer-patient']);
  });

  it('cancels the running search when the page is closed', () => {
    const running = new Subject<IPagedReportEntry>();
    reportService.searchReportEntries.and.returnValue(running.asObservable());

    component.loadReportEntries();
    component.ngOnDestroy();

    expect(running.observed).toBeFalse();
  });
});

// LEGLINK-1216: the report stays, with its status and history; only its clinical data is going or gone.
describe('ViewReportComponent retention', () => {
  let component: ViewReportComponent;
  let dialog: jasmine.SpyObj<MatDialog>;
  let facilityView: jasmine.SpyObj<FacilityViewService>;

  beforeEach(() => {
    dialog = jasmine.createSpyObj<MatDialog>('MatDialog', ['open']);
    facilityView = jasmine.createSpyObj<FacilityViewService>('FacilityViewService', ['getReportDownloadUrl']);
    facilityView.getReportDownloadUrl.and.returnValue('/api/Submission/facility-1/report-1');
    component = new ViewReportComponent(
      null!, null!, null!, dialog, facilityView, null!, null!, null!, null!, null!);
    component.facilityId = 'facility-1';
    component.reportId = 'report-1';
  });

  function load(retentionStatus?: string | null): void {
    component.reportSummary = { id: 'report-1', status: 'Submitted', retentionStatus } as IReportSchedule;
  }

  [undefined, null, 'None'].forEach(status => {
    it(`shows nothing and blocks nothing when the status is ${JSON.stringify(status)}`, () => {
      load(status);

      expect(component.retentionMessage).toBe('');
      expect(component.retentionLabel).toBe('');
      expect(component.downloadBlockedReason).toBe('');
      expect(component.reportDownloadUrl).toBe('/api/Submission/facility-1/report-1');
      expect(facilityView.getReportDownloadUrl).toHaveBeenCalledOnceWith('facility-1', 'report-1');
    });
  });

  ['Scrubbed', 'PendingDeletion'].forEach(status => {
    it(`says what happened and refuses the download when the status is ${status}`, () => {
      load(status);

      expect(component.retentionMessage).toContain('The report and its history are kept.');
      expect(component.retentionLabel).not.toBe('');
      expect(component.retentionBadgeClass).toContain('retention-status-');
      expect(component.downloadBlockedReason).toContain('Unavailable');
      expect(component.reportDownloadUrl).toBeNull();
    });
  });

  // The patient dialog has no schedule of its own, so it only knows what it is told here.
  it('tells the patient dialog the retention status of the report', () => {
    load('Scrubbed');

    component.onSelectReport({ patientId: 'patient-1' } as IReportEntry);

    const config = dialog.open.calls.mostRecent().args[1]!;
    expect((config.data as { retentionStatus?: string }).retentionStatus).toBe('Scrubbed');
  });
});
