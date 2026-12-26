import {describe, expect, it} from 'vitest';
import type {EncounterTaskValues} from '../../../api/contracts';
import {isCheckComplete, TASK_ERROR} from '../../tasks/taskCheck';
import {validateEncounter} from './validate';

const SYSTEM = 'https://mysite.org/fhir/encounter-type';
const TARGET = 'http://www.ama-assn.org/go/cpt|99221';

const COMPLETE: EncounterTaskValues = {
  codeSystems: [SYSTEM],
  mappings: [{system: SYSTEM, code: 'IP', display: 'Initial', encounterType: TARGET}]
};

describe('validateEncounter', () => {
  it('accepts one complete mapping', () => {
    expect(isCheckComplete(validateEncounter(COMPLETE))).toBe(true);
  });

  it('marks empty values missing, with no errors', () => {
    const check = validateEncounter({});

    expect(check.errors).toEqual({});
    expect(check.missing).toEqual(['codeSystems[0]', 'mappings']);
  });

  it('marks each blank part of a row missing, as the BFF does', () => {
    const check = validateEncounter({
      codeSystems: [SYSTEM],
      mappings: [{system: SYSTEM}, ...COMPLETE.mappings!]
    });

    expect(check.missing).toEqual(expect.arrayContaining(['mappings[0].code', 'mappings[0].encounterType']));
    expect(check.missing).not.toContain('mappings');
  });

  it('needs a code system address once a row has content', () => {
    const check = validateEncounter({
      codeSystems: [''],
      mappings: [{system: '', code: 'IP', encounterType: TARGET}]
    });

    expect(check.missing).toContain('codeSystems[0]');
    expect(check.missing).toContain('mappings[0].system');
  });

  it('refuses a code system that is not an https:// address', () => {
    const check = validateEncounter({
      ...COMPLETE,
      codeSystems: ['http://mysite.org/x']
    });

    expect(check.errors).toEqual({'codeSystems[0]': TASK_ERROR.invalidUrl});
  });

  it('flags a repeated code under the same system, ignoring case', () => {
    const row = COMPLETE.mappings![0];
    const check = validateEncounter({
      codeSystems: [SYSTEM],
      mappings: [row, {...row, code: 'ip'}]
    });

    expect(check.errors).toEqual({
      'mappings[1].code': TASK_ERROR.duplicateRow
    });
  });

  it('allows the same code under another system', () => {
    const other = 'https://other.org/types';
    const row = COMPLETE.mappings![0];
    const check = validateEncounter({
      codeSystems: [SYSTEM, other],
      mappings: [row, {...row, system: other}]
    });

    expect(isCheckComplete(check)).toBe(true);
  });

  it('refuses text that is too long and lists that are too long', () => {
    const long = 'x'.repeat(257);
    const check = validateEncounter({
      codeSystems: [SYSTEM],
      mappings: [{...COMPLETE.mappings![0], code: long}]
    });

    expect(check.errors['mappings[0].code']).toBe(TASK_ERROR.tooLong);
    const many = validateEncounter({
      mappings: Array.from({length: 2001}, () => ({}))
    });
    expect(many.errors.mappings).toBe(TASK_ERROR.tooManyRows);
  });
});
