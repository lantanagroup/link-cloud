import { inject, InjectionToken } from '@angular/core';
import { Observable } from 'rxjs';

import {
  IRubricDefinition,
  IRubricDetail,
  IRubricIdSemverCheck,
  IRubricSettings,
  IRubricValidationResult,
  IRubricVersionDetail,
  IRubricVersionSummary,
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
   * Reads a pasted or uploaded definition (YAML or JSON) without saving anything, for Import into draft. The answer
   * carries the definition whenever the text could be read, valid or not, and the service's problems with it.
   */
  readDefinition(text: string, format: RubricDefinitionFormat): Observable<IRubricValidationResult>;
  /**
   * Saves a draft in place. Given the checksum of the draft as it was read, a draft saved by someone else since
   * then is kept, and this fails with status 412; without it (Save mine anyway) the draft is replaced whatever it
   * holds. 400 with `errors` when the definition is refused, 409 when the version is published or retired.
   * With `mustNotExist` (the first save of a new rubric) it fails with 412 when the version already exists.
   */
  saveDraft(definition: IRubricDefinition, expectedChecksum: string | null, mustNotExist?: boolean): Observable<IRubricVersionSummary>;
  /** Whether an id and a version being typed for a new rubric or version are well formed and free. Creates nothing. */
  checkIdAndSemver(rubricId: string, semver: string): Observable<IRubricIdSemverCheck>;
  /**
   * Publishes a draft: from then on validation uses it, and it can't be changed. 409 when it is not a draft, when
   * this environment requires a dry run and the draft's definition hasn't had one, or when the draft was saved again
   * while it was being published.
   */
  publish(rubricId: string, semver: string): Observable<IRubricVersionSummary>;
  /**
   * Retires a draft (abandoned, kept for the record) or a published version. 409 when it is already retired, or when it
   * is the only published version of the rubric the reporting pipeline validates against.
   */
  retire(rubricId: string, semver: string): Observable<IRubricVersionSummary>;
  /**
   * Deletes a draft; a rubric's only version takes the rubric with it. Given the checksum the draft was read with, a
   * draft saved again since is kept and this fails with 412. 409 when the version is no longer a draft.
   */
  deleteDraft(rubricId: string, semver: string, expectedChecksum: string | null): Observable<void>;
}

/** The editor's API. Provided at the root as the real service; tests provide FakeRubricEditorApi instead. */
export const RUBRIC_EDITOR_API = new InjectionToken<RubricEditorApi>('RUBRIC_EDITOR_API', {
  providedIn: 'root',
  factory: () => inject(HttpRubricEditorApi)
});

