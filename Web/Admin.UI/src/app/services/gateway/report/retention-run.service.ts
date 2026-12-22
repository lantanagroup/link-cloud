import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { catchError, Observable } from 'rxjs';

import {
  IPagedRetentionRuns,
  IRetentionRunDetail,
  IRetentionRunStarted,
  IRetentionSettings
} from '../../../interfaces/report/retention-run.interface';
import { AppConfigService } from '../../app-config.service';
import { ErrorHandlingService } from '../../error-handling.service';

/** Reads the retention cleanup history from the Report service, and requests a cleanup. */
@Injectable({
  providedIn: 'root'
})
export class RetentionRunService {
  constructor(private http: HttpClient,
              private errorHandler: ErrorHandlingService,
              private appConfigService: AppConfigService) {
  }

  private get reportPath(): string {
    return `${this.appConfigService.config?.baseApiUrl}/report`;
  }

  private get runsPath(): string {
    return `${this.reportPath}/retention-runs`;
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

  getSettings(): Observable<IRetentionSettings> {
    return this.http.get<IRetentionSettings>(`${this.reportPath}/retention-settings`)
      .pipe(catchError((error: HttpErrorResponse) => this.handleError(error)));
  }

  /** Requests a cleanup of reports older than the window, an ISO-8601 duration such as P3M. */
  start(window: string): Observable<IRetentionRunStarted> {
    return this.http.post<IRetentionRunStarted>(this.runsPath, { window })
      .pipe(catchError((error: HttpErrorResponse) => this.handleError(error)));
  }

  // The screens show the failure themselves, so a toast would only repeat it.
  private handleError(error: HttpErrorResponse): Observable<never> {
    return this.errorHandler.handleError(error, false);
  }
}
