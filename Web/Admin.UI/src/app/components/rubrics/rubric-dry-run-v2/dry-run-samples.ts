// The samples the dry run page offers (V8 mockup): made-up data, no real patient.

const bundle = (entries: object[]): string =>
  JSON.stringify({ resourceType: 'Bundle', type: 'collection', entry: entries.map(resource => ({ resource })) }, null, 2);

/** A small, mostly clean Bundle. */
export const GOOD_SAMPLE = bundle([
  {
    resourceType: 'Patient', id: 'pt-001',
    meta: { profile: ['http://hl7.org/fhir/us/core/StructureDefinition/us-core-patient'] },
    name: [{ family: 'Rivera', given: ['Ana'] }], gender: 'female', birthDate: '1984-03-12'
  },
  {
    resourceType: 'Observation', id: 'obs-hr-01', status: 'final',
    code: { coding: [{ system: 'http://loinc.org', code: '8867-4', display: 'Heart rate' }], text: 'Heart rate' },
    subject: { reference: 'Patient/pt-001' }, effectiveDateTime: '2026-10-18T09:30:00Z',
    valueQuantity: { value: 72, unit: 'beats/minute', system: 'http://unitsofmeasure.org', code: '/min' }
  },
  { resourceType: 'Encounter', id: 'enc-01', status: 'finished', class: { code: 'IMP' }, subject: { reference: 'Patient/pt-001' } }
]);

/** A Bundle with realistic problems, to see how a run with many findings looks. */
export const BAD_SAMPLE = bundle([
  // no name, birth date or gender; observations with no status, local codes and implausible values
  { resourceType: 'Patient', id: 'pt-002' },
  ...[1, 2, 3].map(i => ({
    resourceType: 'Observation', id: `obs-temp-0${i}`,
    code: { coding: [{ system: 'urn:oid:2.16.840.1.113883.3.7.4.798268.7025', code: `local-${i}` }] },
    subject: { reference: 'Patient/pt-002' }, effectiveDateTime: '2025-07-02T14:10:00Z',
    valueQuantity: { value: 400 + i * 4, unit: 'Cel' }
  })),
  ...[1, 2].map(i => ({ resourceType: 'Encounter', id: `enc-00${i}`, subject: { reference: 'Patient/pt-002' } }))
]);
