import { IRubricDefinition, RubricDefinitionFormat } from '../../../interfaces/validation/rubric.interface';
import { SCORING_TYPES } from '../scoring-types';

// A rubric definition brought in as text, pasted or from a file: shared by the New rubric panel's Import file and
// the editor's Import into draft, so both accept the same files and read them the same way.

/** The files a definition may come from, as a file input's accept attribute. */
export const DEFINITION_FILE_TYPES = '.yaml,.yml,.json';

/**
 * Whether the text is YAML or JSON, which the service needs told (the request's Content-Type). The file's name
 * says when there is one; otherwise a JSON definition starts with a brace or bracket and a YAML one does not.
 */
export function definitionFormat(text: string, fileName?: string | null): RubricDefinitionFormat {
  if (fileName) {
    return /\.json$/i.test(fileName) ? 'json' : 'yaml';
  }
  return /^\s*[{[]/.test(text) ? 'json' : 'yaml';
}

/** The definition "Load sample data" fills in: one check in each of three dimensions. */
export const SAMPLE_DEFINITION: IRubricDefinition = {
  id: 'bundle-all-dimensions-v1',
  semver: '1.2.0',
  description: 'All-dimensions demo rubric',
  owner: 'qa',
  dimensions: ['CONFORMANCE', 'COMPLETENESS', 'TERMINOLOGY'],
  applicableContext: { fhirResources: ['Patient', 'Observation'], workflowTags: ['nhsn-dqm'] },
  scoringPolicy: { type: SCORING_TYPES.dimensionStatus, rollup: 'worst-of' },
  checks: [
    { id: 'conf-patient', type: 'FHIR_CONFORMANCE', dimension: 'CONFORMANCE', severityOverride: 'ERROR', ordinal: 0,
      parameters: { profiles: ['http://hl7.org/fhir/us/core/StructureDefinition/us-core-patient'] } },
    { id: 'patient-name-present', type: 'COMPLETENESS', dimension: 'COMPLETENESS', severityOverride: 'WARNING', ordinal: 1,
      parameters: { expression: 'Patient.name.exists()', failureMessage: 'Patient has no name', code: 'PT-NAME-001' } },
    { id: 'gender-vs', type: 'VALUESET', dimension: 'TERMINOLOGY', severityOverride: 'ERROR', ordinal: 2, enabled: true,
      parameters: { path: 'Patient.gender', valueSet: 'http://hl7.org/fhir/ValueSet/administrative-gender' } }
  ]
};

/** The sample as the text box shows it. */
export const SAMPLE_DEFINITION_TEXT = JSON.stringify(SAMPLE_DEFINITION, null, 2);
