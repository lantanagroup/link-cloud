import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';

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
import { RubricApiError, RubricService } from '../../../../services/gateway/validation/rubric.service';
// a type-only import: rubric-editor-api.ts imports this class for its default, so a value import would be circular
import type { RubricEditorApi } from './rubric-editor-api';

/** The editor API backed by the Validation service, through the existing RubricService. */
@Injectable({ providedIn: 'root' })
export class HttpRubricEditorApi implements RubricEditorApi {
  private readonly rubrics = inject(RubricService);

  getRubric(rubricId: string): Observable<IRubricDetail> {
    return this.rubrics.getRubric(rubricId);
  }

  getVersion(rubricId: string, semver: string): Observable<IRubricVersionDetail> {
    return this.rubrics.getVersion(rubricId, semver);
  }

  /** The settings, or an error saying why they could not be read (RubricService answers a failure with null). */
  getSettings(): Observable<IRubricSettings | null> {
    return this.rubrics.getSettings().pipe(map(settings => {
      if (!settings) {
        throw new RubricApiError(this.rubrics.settingsError ?? '', 0);
      }
      return settings;
    }));
  }

  exportDefinition(rubricId: string, semver: string, format: RubricDefinitionFormat): Observable<string> {
    return this.rubrics.exportDefinition(rubricId, semver, format);
  }

  readDefinition(text: string, format: RubricDefinitionFormat): Observable<IRubricValidationResult> {
    // $validate reads YAML or JSON and saves nothing; the browser needs no YAML reader of its own
    return this.rubrics.validateText(text, format);
  }

  saveDraft(definition: IRubricDefinition, expectedChecksum: string | null, mustNotExist = false): Observable<IRubricVersionSummary> {
    return this.rubrics.saveDraft(definition, { ...(expectedChecksum ? { expectedChecksum } : {}), mustNotExist });
  }

  checkIdAndSemver(rubricId: string, semver: string): Observable<IRubricIdSemverCheck> {
    return this.rubrics.checkIdAndSemver(rubricId, semver);
  }

  publish(rubricId: string, semver: string): Observable<IRubricVersionSummary> {
    return this.rubrics.publish(rubricId, semver);
  }

  retire(rubricId: string, semver: string): Observable<IRubricVersionSummary> {
    return this.rubrics.retire(rubricId, semver);
  }

  deleteDraft(rubricId: string, semver: string, expectedChecksum: string | null): Observable<void> {
    return this.rubrics.deleteDraft(rubricId, semver, expectedChecksum ?? undefined);
  }
}
