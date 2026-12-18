import { inject, InjectionToken } from '@angular/core';
import { Observable } from 'rxjs';

import {
  IRubricDefinition,
  IRubricDetail,
  IRubricSettings,
  IRubricVersionDetail,
  IRubricVersionSummary,
  IRubricValidationResult,
  RubricDefinitionFormat
} from '../../../../interfaces/validation/rubric.interface';
import { HttpRubricEditorApi } from './http-rubric-editor-api';

/**
 * What the V2 rubric editor needs from the Validation service. Components never call HttpClient or
 * RubricService directly; they go through this. Methods are added here as each build step needs them.
 * Every method fails with a RubricApiError.
 *
 * The app always uses the real service (HttpRubricEditorApi). Where the service has no endpoint yet, the
 * HTTP implementation says so in that method, and the gap is listed in the API gaps doc. Unit tests swap
 * in FakeRubricEditorApi, so they need no backend.
 */
export interface RubricEditorApi {
  getRubric(rubricId: string): Observable<IRubricDetail>;
  getVersion(rubricId: string, semver: string): Observable<IRubricVersionDetail>;
  /** Null when the service could not say; the editor then falls back to its defaults. */
  getSettings(): Observable<IRubricSettings | null>;
  /** The version's definition as a file, for Export and Copy to clipboard. */
  exportDefinition(rubricId: string, semver: string, format: RubricDefinitionFormat): Observable<string>;
  /**
   * Saves a draft in place. Given the checksum of the draft as it was read, a draft saved by someone else since
   * then is kept, and this fails with status 412; without it (Save mine anyway) the draft is replaced whatever it
   * holds. 400 with `errors` when the definition is refused, 409 when the version is published or retired.
   */
  saveDraft(definition: IRubricDefinition, expectedChecksum: string | null): Observable<IRubricVersionSummary>;
  /**
   * Checks a definition with the service's own rules without saving it ($validate). Answers a result whether
   * or not it is valid; each error is worded `<where>: <what>`.
   */
  validate(definition: IRubricDefinition): Observable<IRubricValidationResult>;
}

/** The editor's API. Provided at the root as the real service; tests provide FakeRubricEditorApi instead. */
export const RUBRIC_EDITOR_API = new InjectionToken<RubricEditorApi>('RUBRIC_EDITOR_API', {
  providedIn: 'root',
  factory: () => inject(HttpRubricEditorApi)
});

