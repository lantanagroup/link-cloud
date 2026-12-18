import { inject, Injectable } from '@angular/core';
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
import { RubricService } from '../../../../services/gateway/validation/rubric.service';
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

  getSettings(): Observable<IRubricSettings | null> {
    return this.rubrics.getSettings();
  }

  exportDefinition(rubricId: string, semver: string, format: RubricDefinitionFormat): Observable<string> {
    return this.rubrics.exportDefinition(rubricId, semver, format);
  }

  saveDraft(definition: IRubricDefinition, expectedChecksum: string | null): Observable<IRubricVersionSummary> {
    return this.rubrics.saveDraft(definition, expectedChecksum ? { expectedChecksum } : {});
  }

  validate(definition: IRubricDefinition): Observable<IRubricValidationResult> {
    return this.rubrics.validate(definition);
  }
}
