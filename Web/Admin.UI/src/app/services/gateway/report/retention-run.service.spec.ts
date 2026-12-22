import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { throwError } from 'rxjs';

import { AppConfigService } from '../../app-config.service';
import { ErrorHandlingService } from '../../error-handling.service';
import { RetentionRunService } from './retention-run.service';

const BASE = 'http://link.test/api';

describe('RetentionRunService', () => {
  let service: RetentionRunService;
  let http: HttpTestingController;
  let errorHandler: jasmine.SpyObj<ErrorHandlingService>;

  beforeEach(() => {
    errorHandler = jasmine.createSpyObj<ErrorHandlingService>('ErrorHandlingService', ['handleError']);
    errorHandler.handleError.and.callFake((error: unknown) => throwError(() => error));

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ErrorHandlingService, useValue: errorHandler },
        { provide: AppConfigService, useValue: { config: { baseApiUrl: BASE } } }
      ]
    });

    service = TestBed.inject(RetentionRunService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('asks for the page and page size it is given', () => {
    service.search(2, 25).subscribe();

    const request = http.expectOne(r => r.url === `${BASE}/report/retention-runs`);
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('pageNumber')).toBe('2');
    expect(request.request.params.get('pageSize')).toBe('25');
    request.flush({ records: [], metadata: {} });
  });

  it('encodes the run id in the path', () => {
    service.getRun('a/b').subscribe();

    http.expectOne(`${BASE}/report/retention-runs/a%2Fb`).flush({});
  });

  it('reads the settings', () => {
    service.getSettings().subscribe();

    expect(http.expectOne(`${BASE}/report/retention-settings`).request.method).toBe('GET');
  });

  it('requests a cleanup with the window it is given', () => {
    service.start('P3M').subscribe();

    const request = http.expectOne(`${BASE}/report/retention-runs`).request;
    expect(request.method).toBe('POST');
    expect(request.body).toEqual({ window: 'P3M' });
  });

  it('leaves the error to the screen, without a toast', () => {
    let failed = false;
    service.getRun('run-1').subscribe({ error: () => (failed = true) });

    http.expectOne(`${BASE}/report/retention-runs/run-1`).flush({}, { status: 500, statusText: 'Server Error' });

    expect(failed).toBeTrue();
    expect(errorHandler.handleError.calls.mostRecent().args[1]).toBeFalse();
  });
});
