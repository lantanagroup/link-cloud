import { Subject, of, throwError } from 'rxjs';
import { MatDialog } from '@angular/material/dialog';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { FacilityViewService } from '../facility-view.service';
import { IPagedReportEntry, IReportEntry, IReportEntrySummary } from '../../../../interfaces/report/report-entry.interface';
import { PatientReportingStatus } from '../../../../interfaces/report/patient-reporting-status';
import { IReportSchedule } from '../../../../interfaces/report/report-schedule.interface';
import { ViewReportComponent } from './view-report.component';
import { AcquisitionLogService } from '../../acquisition-log/acquisition-log.service';
import { LoadingService } from '../../../../services/loading.service';
import { ErrorHandlingService } from '../../../../services/error-handling.service';
import { ReportService } from '../../../../services/gateway/report/report.service';
import { ChartColorService } from '../../../../services/chart-color.service';
import { FailedPatientsDialogComponent } from '../../../reports/failed-patients-dialog/failed-patients-dialog.component';
import {
  IDataAcquisitionLogStatistics
} from '../../../../interfaces/data-acquisition/data-acquisition-log-statistics.interface';

/**
 * LEGLINK-1236: the patient list shows one Reporting Status in place of the older pair, filters and
 * sorts by it, and charts it.
 *
 * Built without TestBed on purpose. The constructor is pure parameter assignment, so instantiating
 * directly keeps the spec independent of the services the component injects.
 */
describe('ViewReportComponent patient reporting status', () => {
  const emptyPage: IPagedReportEntry = {
    records: [],
    metadata: { pageSize: 10, pageNumber: 1, totalCount: 0, totalPages: 0 },
  };
  // searchReportEntries(facilityId, patientId, reportScheduleId, patientReportingStatuses, reportType, sortBy, ...)
  const STATUSES = 3;
  const SORT_BY = 5;

  let reportService: jasmine.SpyObj<ReportService>;
  let dialog: jasmine.SpyObj<MatDialog>;
  let component: ViewReportComponent;

  function create(queryParams: Record<string, string> = {}): ViewReportComponent {
    const route = {
      snapshot: {
        paramMap: convertToParamMap({ facilityId: 'facility-1', reportId: 'report-1' }),
        queryParamMap: convertToParamMap(queryParams),
      },
    } as ActivatedRoute;
    const chartColors = jasmine.createSpyObj<ChartColorService>('ChartColorService', ['getColorMap']);
    chartColors.getColorMap.and.returnValue({});
    return new ViewReportComponent(
      null!, route, null!, dialog, null!, null!,
      jasmine.createSpyObj<LoadingService>('LoadingService', ['show', 'hide']),
      reportService, chartColors, null!);
  }

  function summary(patientReportingStatusCounts?: Record<string, number>): IReportEntrySummary {
    return { reportTypeCounts: {}, reportingStatusCounts: {}, submissionStatusCounts: {}, patientReportingStatusCounts };
  }

  const lastSearch = () => reportService.searchReportEntries.calls.mostRecent().args;

  beforeEach(() => {
    reportService = jasmine.createSpyObj<ReportService>(
      'ReportService', ['searchReportEntries', 'getReportSchedule', 'getReportEntrySummary']);
    reportService.searchReportEntries.and.returnValue(of(emptyPage));
    reportService.getReportSchedule.and.returnValue(of({ id: 'report-1', reportTypes: [] } as unknown as IReportSchedule));
    reportService.getReportEntrySummary.and.returnValue(of(summary({})));
    dialog = jasmine.createSpyObj<MatDialog>('MatDialog', ['open']);
    component = create();
  });

  it('shows one Reporting Status column where the two older statuses were', () => {
    expect(component.displayedColumns)
      .toEqual(['id', 'measure', 'resourceCount', 'patientReportingStatus', 'validation', 'submitReportDateTime', 'action']);
  });

  // The validation result has its own column: it is not one more Reporting Status.
  it('shows the validation result beside the Reporting Status', () => {
    expect(component.validationOutcome(true)?.label).toBe('Passed');
    expect(component.validationOutcome(false)?.label).toBe('Not passed');
    expect(component.validationOutcome(null)).toBeUndefined();
    expect(component.validationMessageCount(3)).toBe('3 messages');
  });

  it('cannot sort by the validation result, which the API does not sort', () => {
    component.onSortChange({ active: 'validation', direction: 'asc' });

    expect(lastSearch()[SORT_BY]).toBeUndefined();
  });

  it('offers every Reporting Status as a filter', () => {
    expect(component.patientReportingStatuses).toEqual(Object.values(PatientReportingStatus));
  });

  it('loads every patient when no status is chosen', () => {
    component.ngOnInit();

    expect(lastSearch()[STATUSES]).toBeUndefined();
  });

  it('asks for the chosen statuses and returns to the first page', () => {
    component.ngOnInit();
    component.paginationMetadata.pageNumber = 4;
    component.selectedPatientReportingStatuses = [PatientReportingStatus.Validation, PatientReportingStatus.Failed];

    component.onPatientReportingStatusFilterChange();

    expect(lastSearch()[STATUSES]).toEqual([PatientReportingStatus.Validation, PatientReportingStatus.Failed]);
    expect(component.paginationMetadata.pageNumber).toBe(0);
  });

  it('sorts by the Reporting Status', () => {
    component.onSortChange({ active: 'patientReportingStatus', direction: 'desc' });

    expect(lastSearch()[SORT_BY]).toBe('PatientReportingStatus');
    expect(component.sortOrder).toBe('descending');
  });

  it('clearing the filters clears the status', () => {
    component.selectedPatientReportingStatuses = [PatientReportingStatus.Failed];

    component.clearFilters();

    expect(component.selectedPatientReportingStatuses).toEqual([]);
    expect(lastSearch()[STATUSES]).toBeUndefined();
  });

  // The report listings open a report on its failed patients by naming the status in the address.
  it('opens already filtered when the address names a status', () => {
    component = create({ reportingStatus: 'Failed' });

    component.ngOnInit();

    expect(component.selectedPatientReportingStatuses).toEqual([PatientReportingStatus.Failed]);
    expect(lastSearch()[STATUSES]).toEqual([PatientReportingStatus.Failed]);
  });

  it('ignores a status in the address that is not one', () => {
    component = create({ reportingStatus: 'Nonsense' });

    component.ngOnInit();

    expect(component.selectedPatientReportingStatuses).toEqual([]);
    expect(lastSearch()[STATUSES]).toBeUndefined();
  });

  describe('chart', () => {
    it('counts patients per status under its label, from the first stage to the last', () => {
      reportService.getReportEntrySummary.and.returnValue(of(summary({
        Submitted: 7, Failed: 2, InitialAcquisition: 3, NotReportable: 4, Validation: 0,
      })));

      component.loadReportEntrySummary();

      expect(Object.entries(component.patientReportingStatusData)).toEqual([
        ['Initial Acquisition', 3], ['Submitted', 7], ['Failed', 2], ['Not Reportable', 4],
      ]);
    });

    it('keeps a status it does not know, under its own name', () => {
      reportService.getReportEntrySummary.and.returnValue(of(summary({ Quarantined: 1, Submitted: 2 })));

      component.loadReportEntrySummary();

      expect(Object.entries(component.patientReportingStatusData)).toEqual([['Submitted', 2], ['Quarantined', 1]]);
    });

    it('has a colour for every slice it can show', () => {
      Object.values(PatientReportingStatus).forEach(status => {
        expect(component.patientReportingStatusColors[component.reportingStatusLabel(status)])
          .withContext(`no colour registered for ${status}`)
          .toBeDefined();
      });
    });

    it('is empty for a Report service that does not send the counts', () => {
      reportService.getReportEntrySummary.and.returnValue(of(summary(undefined)));

      component.loadReportEntrySummary();

      expect(component.patientReportingStatusData).toEqual({});
      expect(component.failedPatientCount).toBe(0);
    });

    it('filters the patient list to the status of the slice that was picked', () => {
      component.paginationMetadata.pageNumber = 2;

      component.onPatientReportingStatusSliceSelected('Initial Evaluation');

      expect(component.selectedPatientReportingStatuses).toEqual([PatientReportingStatus.InitialEvaluation]);
      expect(lastSearch()[STATUSES]).toEqual([PatientReportingStatus.InitialEvaluation]);
      expect(component.paginationMetadata.pageNumber).toBe(0);
    });

    it('does nothing for a slice that is not a status', () => {
      component.onPatientReportingStatusSliceSelected('Something else');

      expect(reportService.searchReportEntries).not.toHaveBeenCalled();
    });
  });

  describe('critical reporting issues', () => {
    it('counts the failed patients from the patient summary', () => {
      reportService.getReportEntrySummary.and.returnValue(of(summary({ Failed: 3, Submitted: 10 })));

      component.loadReportEntrySummary();

      expect(component.failedPatientCount).toBe(3);
    });

    it('clears once no patient is failed any more', () => {
      reportService.getReportEntrySummary.and.returnValues(of(summary({ Failed: 3 })), of(summary({ NotReportable: 3 })));

      component.loadReportEntrySummary();
      component.loadReportEntrySummary();

      expect(component.failedPatientCount).toBe(0);
    });

    it('narrows the patient list to the failed patients', () => {
      component.paginationMetadata.pageNumber = 3;

      component.onShowFailedPatients();

      expect(component.selectedPatientReportingStatuses).toEqual([PatientReportingStatus.Failed]);
      expect(lastSearch()[STATUSES]).toEqual([PatientReportingStatus.Failed]);
      expect(component.paginationMetadata.pageNumber).toBe(0);
    });
  });

  describe('a failed patient', () => {
    it('is the only one whose status opens anything', () => {
      const opens = Object.values(PatientReportingStatus).filter(component.isFailedReportingStatus);

      expect(opens).toEqual([PatientReportingStatus.Failed]);
    });

    it('opens its error, without asking the server for it again', () => {
      component.ngOnInit();
      const entry = {
        patientId: 'patient-1', patientReportingStatus: PatientReportingStatus.Failed, errorMessage: 'Query timed out',
      } as IReportEntry;

      component.onViewFailure(entry);

      const [dialogComponent, config] = dialog.open.calls.mostRecent().args;
      expect(dialogComponent).toBe(FailedPatientsDialogComponent);
      expect(config!.data).toEqual({ facilityId: 'facility-1', reportId: 'report-1', entry });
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
    component.reportSummary = {
      id: 'report-1', reportStatus: 'Completed', completedDate: '2026-12-01T00:00:00Z', retentionStatus
    } as IReportSchedule;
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
