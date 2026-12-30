import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { throwError } from 'rxjs';

import { PatientReportingStatus } from '../../../interfaces/report/patient-reporting-status';
import { AppConfigService } from '../../app-config.service';
import { ErrorHandlingService } from '../../error-handling.service';
import { ReportService } from './report.service';

const BASE = 'http://link.test/api';

describe('ReportService patient search', () => {
  let service: ReportService;
  let http: HttpTestingController;

  beforeEach(() => {
    const errorHandler = jasmine.createSpyObj<ErrorHandlingService>('ErrorHandlingService', ['handleError']);
    errorHandler.handleError.and.callFake((error: unknown) => throwError(() => error));

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ErrorHandlingService, useValue: errorHandler },
        { provide: AppConfigService, useValue: { config: { baseApiUrl: BASE } } }
      ]
    });

    service = TestBed.inject(ReportService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  // LEGLINK-1236: the patient list filters by the one Reporting Status, by name.
  it('sends one patientReportingStatuses parameter per selected status', () => {
    service.searchReportEntries(
      'facility-1', undefined, 'report-1',
      [PatientReportingStatus.Failed, PatientReportingStatus.InitialEvaluation]).subscribe();

    const request = http.expectOne(r => r.url === `${BASE}/entries/search`);
    expect(request.request.params.getAll('patientReportingStatuses')).toEqual(['Failed', 'InitialEvaluation']);
    expect(request.request.params.get('facilityId')).toBe('facility-1');
    expect(request.request.params.get('reportScheduleId')).toBe('report-1');
    request.flush({ records: [], metadata: {} });
  });

  [undefined, []].forEach(statuses => {
    it(`does not filter by status when given ${JSON.stringify(statuses)}`, () => {
      service.searchReportEntries('facility-1', undefined, 'report-1', statuses).subscribe();

      const request = http.expectOne(r => r.url === `${BASE}/entries/search`);
      expect(request.request.params.has('patientReportingStatuses')).toBeFalse();
      request.flush({ records: [], metadata: {} });
    });
  });

  it('no longer sends the two statuses the Reporting Status replaced', () => {
    service.searchReportEntries('facility-1', 'patient-1', 'report-1', [PatientReportingStatus.Submitted],
      'MeasureA', 'PatientReportingStatus', 'descending', 25, 2).subscribe();

    const request = http.expectOne(r => r.url === `${BASE}/entries/search`);
    const params = request.request.params;
    expect(params.has('reportingStatuses')).toBeFalse();
    expect(params.has('submissionStatuses')).toBeFalse();
    expect(params.has('submissionStatusIsNull')).toBeFalse();
    expect(params.get('patientId')).toBe('patient-1');
    expect(params.get('reportType')).toBe('MeasureA');
    expect(params.get('sortBy')).toBe('PatientReportingStatus');
    expect(params.get('sortOrder')).toBe('1');
    expect(params.get('pageSize')).toBe('25');
    expect(params.get('pageNumber')).toBe('2');
    request.flush({ records: [], metadata: {} });
  });
});
