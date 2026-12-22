import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { catchError, Observable } from 'rxjs';

import { IPagedRetentionRuns, IRetentionRunDetail } from '../../../interfaces/report/retention-run.interface';
import { AppConfigService } from '../../app-config.service';
import { ErrorHandlingService } from '../../error-handling.service';

/** Reads the retention cleanup history from the Report service. */
@Injectable({
  providedIn: 'root'
})
export class RetentionRunService {
  constructor(private http: HttpClient,
              private errorHandler: ErrorHandlingService,
              private appConfigService: AppConfigService) {
  }

  private get runsPath(): string {
    return `${this.appConfigService.config?.baseApiUrl}/report/retention-runs`;
  }

  /** One page of runs, newest first. The first page is 1. */
  search(pageNumber: number, pageSize: number): Observable<IPagedRetentionRuns> {
    const params = new HttpParams()
      .set('pageNumber', pageNumber)
      .set('pageSize', pageSize);

    return this.http.get<IPagedRetentionRuns>(this.runsPath, { params })
      .pipe(catchError((error: HttpErrorResponse) => this.handleError(error)));
  }

  getRun(runId: string): Observable<IRetentionRunDetail> {
    return this.http.get<IRetentionRunDetail>(`${this.runsPath}/${encodeURIComponent(runId)}`)
      .pipe(catchError((error: HttpErrorResponse) => this.handleError(error)));
  }

  // The screens show the failure themselves, so a toast would only repeat it.
  private handleError(error: HttpErrorResponse): Observable<never> {
    return this.errorHandler.handleError(error, false);
  }
}
