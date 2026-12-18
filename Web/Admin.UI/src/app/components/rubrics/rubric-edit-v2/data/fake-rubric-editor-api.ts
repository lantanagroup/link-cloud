import { Injectable } from '@angular/core';
import { delay, Observable, of, throwError } from 'rxjs';

import {
  IRubricCheck,
  IRubricDefinition,
  IRubricDetail,
  IRubricSettings,
  IRubricVersionDetail,
  IRubricVersionSummary,
  IRubricValidationResult,
  RubricDefinitionFormat,
  RubricVersionStatus
} from '../../../../interfaces/validation/rubric.interface';
import { RubricApiError } from '../../../../services/gateway/validation/rubric.service';
import { DEFAULT_ROLLUPS, DEFAULT_SCORING_POLICIES, DEFAULT_SEVERITIES } from '../../rubric-draft';
import type { RubricEditorApi } from './rubric-editor-api';

/** How long the fake waits before answering, as a real request would. */
const LATENCY_MS = 250;

const CHECKS: IRubricCheck[] = [
  { id: 'us-core-patient', type: 'FHIR_CONFORMANCE', dimension: 'CONFORMANCE', severityOverride: 'ERROR', ordinal: 1,
    parameters: { profiles: ['http://hl7.org/fhir/us/core/StructureDefinition/us-core-patient'] } },
  { id: 'birthdate-present', type: 'COMPLETENESS', dimension: 'COMPLETENESS', severityOverride: 'WARNING', ordinal: 2,
    parameters: { expression: 'Patient.birthDate.exists()', failureMessage: 'Patient has no birth date' } },
  { id: 'gender-valueset', type: 'VALUESET', dimension: 'TERMINOLOGY', severityOverride: 'ERROR', ordinal: 3,
    parameters: { path: 'Patient.gender', valueSet: 'http://hl7.org/fhir/ValueSet/administrative-gender' } },
  { id: 'birthdate-not-future', type: 'FHIRPATH', dimension: 'PLAUSIBILITY', severityOverride: 'ERROR', ordinal: 4,
    parameters: { expression: 'Patient.birthDate <= today()', failureMessage: 'Birth date is in the future' } },
  { id: 'name-present', type: 'COMPLETENESS', dimension: 'COMPLETENESS', severityOverride: 'WARNING', ordinal: 5, enabled: false,
    parameters: { expression: 'Patient.name.exists()' } }
];

function definition(id: string, semver: string, title: string, checks: IRubricCheck[]): IRubricDefinition {
  return {
    id, semver, title, owner: 'Quality team',
    dimensions: ['CONFORMANCE', 'TERMINOLOGY', 'COMPLETENESS', 'PLAUSIBILITY'],
    applicableContext: { fhirResources: ['Patient'], workflowTags: ['inpatient'] },
    scoringPolicy: { type: 'piqi-dimension-scorecard', rollup: 'worst-of' },
    checks
  };
}

function version(def: IRubricDefinition, status: RubricVersionStatus, n: number, dates: Partial<IRubricVersionDetail> = {}): IRubricVersionDetail {
  return {
    rubricVersionId: n, rubricId: def.id, semver: def.semver, status, checksum: `mock-${def.id}-${def.semver}-${n}`,
    definition: def, createdAt: '2026-11-02T10:00:00Z', createdBy: 'a.katta', ...dates
  };
}

/** Sample rubrics covering every status, so each look of the editor can be opened without a backend. */
const VERSIONS: IRubricVersionDetail[] = [
  version(definition('piqi.patient', '1.2.0', 'Patient demographics', CHECKS), 'DRAFT', 3, { createdAt: '2026-12-14T09:30:00Z' }),
  version(definition('piqi.patient', '1.1.0', 'Patient demographics', CHECKS.slice(0, 4)), 'PUBLISHED', 2,
    { publishedAt: '2026-12-01T12:00:00Z', publishedBy: 'a.katta', dryRunCompletedAt: '2026-12-01T11:50:00Z', dryRunStatus: 'ACCEPTABLE' }),
  version(definition('piqi.patient', '1.0.0', 'Patient demographics', CHECKS.slice(0, 2)), 'RETIRED', 1,
    { publishedAt: '2026-11-03T12:00:00Z', retiredAt: '2026-12-01T12:00:00Z', retiredBy: 'a.katta' }),
  version(definition('piqi.labs', '0.1.0', '', CHECKS.slice(0, 1)), 'DRAFT', 4)
];

const SETTINGS: IRubricSettings = {
  dryRunRequiredForPublish: true,
  pipelineEnabled: false,
  pipelineShadowEnabled: false,
  maxChecks: 200,
  maxPayloadBytes: 5_000_000,
  maxProfiles: 20,
  maxCombinatorChecks: 20,
  maxCombinatorDepth: 2,
  maxApplicableContextEntries: 50,
  checkTypes: [
    { type: 'FHIR_CONFORMANCE', dimension: 'CONFORMANCE', parameters: ['profiles'], supported: true,
      label: 'FHIR conformance', description: 'Validates a resource against FHIR profiles.' },
    { type: 'FHIRPATH', parameters: ['expression', 'failureMessage', 'code'], supported: true,
      label: 'FHIRPath', description: 'Evaluates a FHIRPath expression against the resource.' },
    { type: 'COMPLETENESS', dimension: 'COMPLETENESS', parameters: ['expression', 'failureMessage', 'code'], supported: true,
      label: 'Completeness', description: 'Checks that expected data is present, using a FHIRPath expression.' },
    { type: 'VALUESET', dimension: 'TERMINOLOGY', parameters: ['path', 'valueSet', 'system', 'matchMode', 'checks'], supported: true,
      label: 'Value set', description: 'Checks that a code is in a value set.' }
  ],
  dimensions: ['CONFORMANCE', 'TERMINOLOGY', 'COMPLETENESS', 'PLAUSIBILITY', 'CURRENCY'],
  dimensionDetails: [
    { code: 'CONFORMANCE', label: 'Conformance', description: 'Data follows the structure and rules of the FHIR profiles it claims.' },
    { code: 'TERMINOLOGY', label: 'Terminology', description: 'Codes come from the expected code systems and value sets.' },
    { code: 'COMPLETENESS', label: 'Completeness', description: 'Required and expected data is present.' },
    { code: 'PLAUSIBILITY', label: 'Plausibility', description: 'Values are believable and consistent with each other.' },
    { code: 'CURRENCY', label: 'Currency', description: 'Data is recent enough to be relied on.' }
  ],
  titleMaxLength: 256,
  ownerMaxLength: 128,
  severities: DEFAULT_SEVERITIES,
  scoringPolicies: DEFAULT_SCORING_POLICIES,
  rollups: DEFAULT_ROLLUPS,
  matchModes: ['ANY', 'ALL'],
  fhirResourceTypes: ['Patient', 'Encounter', 'Observation', 'Condition', 'Procedure', 'MedicationRequest', 'Location']
};

function summary(v: IRubricVersionDetail): IRubricVersionSummary {
  const { definition: def, ...rest } = v;
  return {
    ...rest, dimensions: def?.dimensions, applicableContext: def?.applicableContext,
    scoringPolicy: def?.scoringPolicy, checkCount: def?.checks.length
  };
}

/**
 * The editor API served from memory, for unit tests only (the app always uses HttpRubricEditorApi). Answers like the
 * Validation service would, including a RubricApiError with status 404 for an unknown rubric or version.
 */
@Injectable({ providedIn: 'root' })
export class FakeRubricEditorApi implements RubricEditorApi {
  private readonly versions = VERSIONS.map(v => structuredClone(v));
  private saves = 0;

  getRubric(rubricId: string): Observable<IRubricDetail> {
    const mine = this.versions.filter(v => v.rubricId === rubricId);
    if (!mine.length) {
      return this.notFound(`Rubric ${rubricId} was not found.`);
    }
    const latest = mine[0].definition;
    return this.answer({
      rubricId, title: latest?.title, owner: latest?.owner,
      versions: mine.map(summary),
      latestPublishedSemver: mine.find(v => v.status === 'PUBLISHED')?.semver
    });
  }

  getVersion(rubricId: string, semver: string): Observable<IRubricVersionDetail> {
    const found = this.versions.find(v => v.rubricId === rubricId && v.semver === semver);
    return found ? this.answer(structuredClone(found)) : this.notFound(`Version ${semver} of rubric ${rubricId} was not found.`);
  }

  getSettings(): Observable<IRubricSettings | null> {
    return this.answer(structuredClone(SETTINGS));
  }

  exportDefinition(rubricId: string, semver: string, format: RubricDefinitionFormat): Observable<string> {
    const found = this.versions.find(v => v.rubricId === rubricId && v.semver === semver);
    if (!found?.definition) {
      return this.notFound(`Version ${semver} of rubric ${rubricId} was not found.`);
    }
    const json = JSON.stringify(found.definition, null, 2);
    // The real service converts to YAML; the mock has no YAML writer, so it labels the JSON instead.
    return this.answer(format === 'json' ? json : `# fake export: JSON shown, the service returns YAML\n${json}`);
  }

  saveDraft(definition: IRubricDefinition, expectedChecksum: string | null): Observable<IRubricVersionSummary> {
    const found = this.versions.find(v => v.rubricId === definition.id && v.semver === definition.semver);
    if (!found) {
      return this.notFound(`Version ${definition.semver} of rubric ${definition.id} was not found.`);
    }
    if (found.status !== 'DRAFT') {
      return throwError(() => new RubricApiError(`Version ${definition.semver} is ${found.status} and cannot be changed.`, 409));
    }
    if (expectedChecksum && expectedChecksum !== found.checksum) {
      return throwError(() => new RubricApiError('The draft was changed since it was read.', 412));
    }
    // as the service does: the checksum, the update stamp and the dry run change only when the definition does
    if (JSON.stringify(found.definition) !== JSON.stringify(definition)) {
      found.definition = structuredClone(definition);
      found.checksum = `${found.checksum.replace(/~\d+$/, '')}~${++this.saves}`;
      found.updatedAt = new Date().toISOString();
      found.updatedBy = 'tester';
      found.dryRunCompletedAt = undefined;
      found.dryRunStatus = undefined;
    }
    return this.answer(summary(structuredClone(found)));
  }

  /** The service's rules, as far as the tests need them: a rubric scores at least one dimension, and check ids are unique. */
  validate(definition: IRubricDefinition): Observable<IRubricValidationResult> {
    const errors: string[] = [];
    if (!definition.dimensions.length) {
      errors.push('dimensions: must declare at least one dimension');
    }
    const seen = new Set<string>();
    for (const check of definition.checks) {
      if (seen.has(check.id)) {
        errors.push(`checks[${check.id}]: duplicate check id`);
      }
      seen.add(check.id);
    }
    return this.answer({ valid: !errors.length, errors });
  }

  /** As if someone else saved the draft after it was read: the next save with the old checksum is refused. */
  changeBehindTheScenes(rubricId: string, semver: string): void {
    const found = this.versions.find(v => v.rubricId === rubricId && v.semver === semver);
    if (found) {
      found.checksum = `${found.checksum}~other`;
    }
  }

  private answer<T>(value: T): Observable<T> {
    return of(value).pipe(delay(LATENCY_MS));
  }

  private notFound(message: string): Observable<never> {
    return throwError(() => new RubricApiError(message, 404));
  }
}
