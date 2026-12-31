import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { catchError, map, Observable, of, shareReplay, throwError } from 'rxjs';

import { AppConfigService } from '../../app-config.service';
import {
  IRubricApiResponse,
  IRubricCheck,
  IRubricCheckTestResult,
  IRubricCheckTestRun,
  IRubricCopySource,
  IRubricDefinition,
  IRubricDetail,
  IRubricIdSemverCheck,
  IRubricLifecycleEvent,
  IRubricListQuery,
  IRubricPage,
  IRubricRunResult,
  IRubricSavePrecondition,
  IRubricSearchPage,
  IRubricSearchRequest,
  IRubricSettings,
  IRubricSummary,
  IRubricValidationResult,
  IRubricVersionDetail,
  IRubricVersionSummary,
  RubricDefinitionFormat
} from '../../../interfaces/validation/rubric.interface';

/**
 * No answer at all (0), or admin-bff saying the Validation service behind it is down (502) or too slow (504).
 * 503 is not one: the service itself answers 503 with its own message (a check test busy, a sample too large).
 */
const UNREACHABLE_STATUSES = [0, 502, 504];

/** What a call that could not reach the Validation service says, in place of admin-bff's generic text. */
export const SERVICE_UNREACHABLE = 'The Validation service could not be reached. Try again in a moment.';

/**
 * A failed call to the rubric registry. The service says what went wrong in its envelope (`message`, and
 * `errors` when a definition is invalid), which the screens show in place rather than as a toast.
 */
export class RubricApiError extends Error {
  constructor(message: string, readonly status: number, readonly errors: string[] = []) {
    super(message);
    this.name = 'RubricApiError';
  }

  /** True when the Validation service could not be reached, so nothing on the screen can load or save until it is back. */
  get unreachable(): boolean {
    return UNREACHABLE_STATUSES.includes(this.status);
  }

  /** True when the rubric or version asked for does not exist. */
  get notFound(): boolean {
    return this.status === 404;
  }

  /** True when a save was refused because the version is not in the state the caller said it was. */
  get preconditionFailed(): boolean {
    return this.status === 412;
  }

  /** True when the version's status does not allow what was asked: it is published or retired. */
  get conflict(): boolean {
    return this.status === 409;
  }
}

/**
 * A $test-checks answer in a dry run's shape, so the dry run page shows it as it is: each finding carries its check's
 * id (a child check's findings count as its parent's), and a check that could not be evaluated or failed while
 * running is inconclusive unless the scorecard says otherwise.
 */
export function checkTestToRun(test: IRubricCheckTestRun): IRubricRunResult {
  const results = test.results ?? [];
  const findingsOf = (result: IRubricCheckTestResult): NonNullable<IRubricCheckTestResult['findings']> =>
    [...result.findings ?? [], ...(result.children ?? []).flatMap(findingsOf)];
  const inconclusive = Object.fromEntries(results.filter(r => r.outcome === 'SKIPPED' || r.outcome === 'ERROR')
    .map(r => [r.checkId, 'INCONCLUSIVE' as const]));
  return {
    rubricId: '', rubricVersion: '', status: test.status ?? 'INCONCLUSIVE',
    score: { ...test.score, byCheck: { ...inconclusive, ...test.score?.byCheck } },
    findings: results.flatMap(r => findingsOf(r).map(finding => ({ ...finding, checkId: r.checkId }))),
    trace: { checkDurationsMs: Object.fromEntries(results.map(r => [r.checkId, r.durationMs])) }
  };
}

/**
 * The Validation service's rubric registry. Every endpoint answers with an envelope; the methods here
 * return what is inside it, and fail with a {@link RubricApiError}.
 */
@Injectable({
  providedIn: 'root'
})
export class RubricService {
  private settings$?: Observable<IRubricSettings | null>;
  private lastSettingsFailure: RubricApiError | null = null;

  /** Why the last read of the settings failed, in the words of a RubricApiError; null once they are read. */
  get settingsError(): string | null {
    return this.lastSettingsFailure?.message ?? null;
  }

  /** True when the last read of the settings failed because the Validation service could not be reached. */
  get settingsUnreachable(): boolean {
    return this.lastSettingsFailure?.unreachable ?? false;
  }

  constructor(private http: HttpClient, private appConfigService: AppConfigService) {
  }

  private get baseUrl(): string {
    return `${this.appConfigService.config?.baseApiUrl}/validation/rubrics`;
  }

  /** One page of rubrics, each with its versions, newest first. */
  listRubrics(query: IRubricListQuery = {}): Observable<IRubricPage<IRubricSummary>> {
    let params = new HttpParams()
      .set('page', query.page ?? 0)
      .set('size', query.size ?? 20);
    if (query.status) {
      params = params.set('status', query.status);
    }
    if (query.search?.trim()) {
      params = params.set('search', query.search.trim());
    }
    if (query.owner) {
      params = params.set('owner', query.owner);
    }
    if (query.allVersions) {
      params = params.set('allVersions', true);
    }
    if (query.sortBy) {
      params = params.set('sort', `${query.sortBy},${query.sortDirection ?? 'asc'}`);
    }

    return this.http.get<IRubricApiResponse<IRubricPage<IRubricSummary>>>(this.baseUrl, { params }).pipe(
      map(response => response?.data ?? { content: [], page: 0, size: query.size ?? 20, totalElements: 0, totalPages: 0 }),
      catchError(RubricService.toApiError)
    );
  }

  /** One page of rubrics, each with the versions matching every filter, and the version count of each status. */
  searchRubrics(request: IRubricSearchRequest): Observable<IRubricSearchPage> {
    return this.http.post<IRubricApiResponse<IRubricSearchPage>>(`${this.baseUrl}/$search`, request).pipe(
      map(response => RubricService.required(response)),
      catchError(RubricService.toApiError)
    );
  }

  /** A rubric with all its versions, newest first. */
  getRubric(rubricId: string): Observable<IRubricDetail> {
    return this.http.get<IRubricApiResponse<IRubricDetail>>(`${this.baseUrl}/${encodeURIComponent(rubricId)}`).pipe(
      map(response => RubricService.required(response)),
      catchError(RubricService.toApiError)
    );
  }

  /** The first 20 rubrics to copy from whose id contains `search`, each with its versions. */
  searchCopySources(search: string): Observable<IRubricCopySource[]> {
    // shortcut: always the first page of 20, all the copy picker shows; page further if the picker ever needs more
    return this.http.get<IRubricApiResponse<IRubricPage<IRubricCopySource>>>(`${this.baseUrl}/$search-rubric-ids`,
      { params: { search: search.trim(), page: 0, size: 20 } }).pipe(
      map(response => response?.data?.content ?? []),
      catchError(RubricService.toApiError)
    );
  }

  /** One version, with its full definition. */
  getVersion(rubricId: string, semver: string): Observable<IRubricVersionDetail> {
    return this.http.get<IRubricApiResponse<IRubricVersionDetail>>(
      `${this.baseUrl}/${encodeURIComponent(rubricId)}/versions/${encodeURIComponent(semver)}`).pipe(
      map(response => RubricService.required(response)),
      catchError(RubricService.toApiError)
    );
  }

  /** Whether an id and a version being typed are well formed and free, and the next free version. Creates nothing. */
  checkIdAndSemver(rubricId: string, semver: string): Observable<IRubricIdSemverCheck> {
    return this.http.get<IRubricApiResponse<IRubricIdSemverCheck>>(
      `${this.baseUrl}/${encodeURIComponent(rubricId)}/versions/${encodeURIComponent(semver)}/$validate-id-semver`).pipe(
      map(response => RubricService.required(response)),
      catchError(RubricService.toApiError)
    );
  }

  /** A rubric's history, newest first: every time a version was registered, published or retired. */
  getEvents(rubricId: string): Observable<IRubricLifecycleEvent[]> {
    return this.http.get<IRubricApiResponse<IRubricLifecycleEvent[]>>(
      `${this.baseUrl}/${encodeURIComponent(rubricId)}/events`).pipe(
      map(response => response?.data ?? []),
      catchError(RubricService.toApiError)
    );
  }

  /** The owners rubrics have, in order. */
  /** Every owner a rubric version has, once each, in order: the values the search's owner filter matches. */
  getVersionOwners(): Observable<string[]> {
    return this.http.get<IRubricApiResponse<string[]>>(`${this.baseUrl}/$rubric-owners`).pipe(
      map(response => response?.data ?? []),
      catchError(RubricService.toApiError)
    );
  }

  getOwners(): Observable<string[]> {
    return this.http.get<IRubricApiResponse<string[]>>(`${this.baseUrl}/$owners`).pipe(
      map(response => response?.data ?? []),
      catchError(RubricService.toApiError)
    );
  }

  /**
   * How the service treats rubrics. Asked for once and kept: it is configuration, the same for every
   * screen. Null when it could not be read, so a screen can go on without what it would have added; the
   * next screen asks again.
   */
  getSettings(): Observable<IRubricSettings | null> {
    if (!this.settings$) {
      this.settings$ = this.http.get<IRubricApiResponse<IRubricSettings>>(`${this.baseUrl}/$settings`).pipe(
        map(response => {
          this.lastSettingsFailure = null;
          return response?.data ?? null;
        }),
        catchError((error: unknown) => {
          this.settings$ = undefined;
          this.lastSettingsFailure = RubricService.apiError(error);
          return of(null);
        }),
        shareReplay(1)
      );
    }
    return this.settings$;
  }

  /** A version's definition alone, as the text of a file that registering a version accepts as it is. */
  exportDefinition(rubricId: string, semver: string, format: RubricDefinitionFormat): Observable<string> {
    return this.http.get(
      `${this.baseUrl}/${encodeURIComponent(rubricId)}/versions/${encodeURIComponent(semver)}/definition`,
      {
        headers: { Accept: format === 'yaml' ? 'application/yaml' : 'application/json' },
        responseType: 'text'
      }).pipe(
      catchError(RubricService.toApiError)
    );
  }

  /**
   * Checks a definition without saving it. The text is YAML or JSON as given; `format` says which. The
   * answer is a result even when the definition is not valid: only a request the service could not take
   * at all (too large, say) fails.
   */
  validateText(text: string, format: RubricDefinitionFormat): Observable<IRubricValidationResult> {
    return this.http.post<IRubricApiResponse<IRubricValidationResult>>(`${this.baseUrl}/$validate`, text, {
      headers: { 'Content-Type': format === 'yaml' ? 'application/yaml' : 'application/json' }
    }).pipe(
      map(response => RubricService.validationResult(RubricService.required(response))),
      catchError(RubricService.toApiError)
    );
  }

  /** Checks a definition without saving it. */
  validate(definition: IRubricDefinition): Observable<IRubricValidationResult> {
    return this.validateText(JSON.stringify(definition), 'json');
  }

  /**
   * Saves a definition as a draft of its rubric: a new version, or a replacement for the draft already
   * saved under that version number. Fails with a {@link RubricApiError}: `errors` when the definition is
   * not valid, `preconditionFailed` when the precondition did not hold, `conflict` when that version is
   * published or retired.
   */
  saveDraft(definition: IRubricDefinition, precondition: IRubricSavePrecondition = {}): Observable<IRubricVersionSummary> {
    const headers: Record<string, string> = { 'Content-Type': 'application/json' };
    if (precondition.expectedChecksum) {
      headers['If-Match'] = `"${precondition.expectedChecksum}"`;
    }
    if (precondition.mustNotExist) {
      headers['If-None-Match'] = '*';
    }
    return this.http.post<IRubricApiResponse<IRubricVersionSummary>>(
      `${this.baseUrl}/${encodeURIComponent(definition.id)}/versions`, JSON.stringify(definition), { headers }).pipe(
      map(response => RubricService.required(response)),
      catchError(RubricService.toApiError)
    );
  }

  /**
   * Deletes a draft. A published or retired version cannot be deleted; that fails with `conflict`. Given the
   * checksum of the draft as it was read, a draft saved again since then is kept, and that fails with
   * `preconditionFailed`.
   */
  deleteDraft(rubricId: string, semver: string, expectedChecksum?: string): Observable<void> {
    const headers: Record<string, string> = expectedChecksum ? { 'If-Match': `"${expectedChecksum}"` } : {};
    return this.http.delete<void>(
      `${this.baseUrl}/${encodeURIComponent(rubricId)}/versions/${encodeURIComponent(semver)}`, { headers }).pipe(
      map(() => undefined),
      catchError(RubricService.toApiError)
    );
  }

  /**
   * Publishes a draft. From then on it is the version validation uses, and it can no longer be changed.
   * Fails with `conflict` when the version is not a draft, or when this environment requires a dry run
   * and the draft's current definition has not had one.
   */
  publish(rubricId: string, semver: string): Observable<IRubricVersionSummary> {
    return this.lifecycle(rubricId, semver, '$publish');
  }

  /** Retires a version, so validation no longer uses it. Fails with `conflict` when it is already retired. */
  retire(rubricId: string, semver: string): Observable<IRubricVersionSummary> {
    return this.lifecycle(rubricId, semver, '$retire');
  }

  /**
   * Runs a version against a sample, a FHIR resource or Bundle, and returns what it found. Nothing of
   * the result is kept except its outcome and time, which are recorded on the version.
   */
  dryRun(rubricId: string, semver: string, sample: unknown): Observable<IRubricRunResult> {
    return this.http.post<IRubricApiResponse<IRubricRunResult>>(
      `${this.appConfigService.config?.baseApiUrl}/validation/v2/rubrics/${encodeURIComponent(rubricId)}`
      + `/versions/${encodeURIComponent(semver)}/$dry-run`,
      { payload: sample }).pipe(
      map(response => RubricService.required(response)),
      catchError(RubricService.toApiError)
    );
  }

  /**
   * Tries checks that need not be saved against a FHIR resource or Bundle (its text), scored with the draft's policy,
   * and answers in a dry run's shape. Nothing is saved and nothing counts as a dry run.
   */
  testChecks(checks: IRubricCheck[], scoringPolicy: IRubricDefinition['scoringPolicy'], bundle: string): Observable<IRubricRunResult> {
    return this.http.post<IRubricApiResponse<IRubricCheckTestRun>>(`${this.baseUrl}/$test-checks`, { checks, scoringPolicy, bundle }).pipe(
      map(response => checkTestToRun(RubricService.required(response))),
      catchError(RubricService.toApiError)
    );
  }

  private lifecycle(rubricId: string, semver: string, action: string): Observable<IRubricVersionSummary> {
    return this.http.post<IRubricApiResponse<IRubricVersionSummary>>(
      `${this.baseUrl}/${encodeURIComponent(rubricId)}/versions/${encodeURIComponent(semver)}/${action}`, null).pipe(
      map(response => RubricService.required(response)),
      catchError(RubricService.toApiError)
    );
  }

  private static validationResult(result: IRubricValidationResult): IRubricValidationResult {
    return { ...result, valid: result.valid === true, errors: result.errors ?? [] };
  }

  private static toApiError(error: unknown): Observable<never> {
    return throwError(() => RubricService.apiError(error));
  }

  /** Any failure of a call, as the RubricApiError the screens show. */
  private static apiError(error: unknown): RubricApiError {
    if (error instanceof RubricApiError) {
      return error;
    }
    if (error instanceof HttpErrorResponse) {
      if (UNREACHABLE_STATUSES.includes(error.status)) {
        // admin-bff's own text for these ("An error occured in our API...") names a trace id no screen shows
        return new RubricApiError(SERVICE_UNREACHABLE, error.status);
      }
      const body = RubricService.errorBodyOf(error.error);
      const detail = body?.detail || body?.message;
      const message = typeof detail === 'string' && detail
        ? detail
        : `The Validation service returned an error (${error.status}).`;
      const errors = Array.isArray(body?.errors) ? body.errors.filter(e => typeof e === 'string') : [];
      return new RubricApiError(message, error.status, errors);
    }
    return new RubricApiError(error instanceof Error ? error.message : 'An unknown error occurred.', 0);
  }

  // HttpClient returns the error as text when the request expects a text response.
  private static errorBodyOf(body: unknown): {detail?: string; message?: string; errors?: string[]} | null {
    if (typeof body === 'string') {
      try {
        return JSON.parse(body);
      } catch {
        return null;
      }
    }
    return typeof body === 'object' && body !== null ? body : null;
  }

  private static required<T>(response: IRubricApiResponse<T> | null): T {
    if (response?.data === undefined || response.data === null) {
      throw new RubricApiError('The Validation service returned no data.', response?.status ?? 0);
    }
    return response.data;
  }
}
