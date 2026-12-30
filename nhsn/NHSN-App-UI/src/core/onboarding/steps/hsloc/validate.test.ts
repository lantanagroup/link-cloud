import {describe, expect, it} from 'vitest';
import {TASK_ERROR} from '../../tasks/taskCheck';
import {validateHsloc} from './validate';

const SYSTEM_PATH = 'mappings[0].identifierSystem';

function check(identifierSystem: string) {
  return validateHsloc({
    mappings: [{sourceCode: 'W1', identifierSystem, identifierValue: 'LOC-1', hslocCode: '1060-3'}]
  });
}

describe('validateHsloc', () => {
  it('accepts an http or https identifier system with a real host', () => {
    expect(check('https://hospital.example.org/fhir/location').errors).toEqual({});
    expect(check('http://hospital.example.org/loc').errors).toEqual({});
    expect(check('  https://hospital.example.org/loc  ').errors).toEqual({});
  });

  it.each(['not a url', 'urn:oid:1.2.3', 'hospital.example.org/loc', 'https://hospital', 'ftp://hospital.example.org'])(
    'refuses %s as the identifier system',
    value => {
      expect(check(value).errors[SYSTEM_PATH]).toBe(TASK_ERROR.invalidUrl);
    }
  );

  it('reports an empty identifier system as missing, not as a bad address', () => {
    const result = check('   ');
    expect(result.errors[SYSTEM_PATH]).toBeUndefined();
    expect(result.missing).toContain(SYSTEM_PATH);
  });

  it('flags a repeated local code, ignoring case and spaces', () => {
    const row = {identifierSystem: 'https://h.example.org/l', identifierValue: 'V', hslocCode: '1060-3'};
    const result = validateHsloc({mappings: [{...row, sourceCode: 'W1'}, {...row, sourceCode: ' w1 '}]});
    expect(result.errors['mappings[1].sourceCode']).toBe(TASK_ERROR.duplicateRow);
  });

  it('flags a repeated identifier system and value on the later row, ignoring case and spaces', () => {
    const row = {identifierSystem: 'https://h.example.org/l', identifierValue: 'LOC-3W', hslocCode: '1060-3'};
    const result = validateHsloc({
      mappings: [
        {...row, sourceCode: 'ICU-3W'},
        {...row, sourceCode: 'NICU', identifierValue: ' loc-3w '}
      ]
    });
    expect(result.errors).toEqual({'mappings[1].identifierValue': TASK_ERROR.duplicateRow});
  });

  it('allows the same identifier value under another system', () => {
    const row = {identifierValue: 'LOC-3W', hslocCode: '1060-3'};
    const result = validateHsloc({
      mappings: [
        {...row, sourceCode: 'W1', identifierSystem: 'https://a.example.org/l'},
        {...row, sourceCode: 'W2', identifierSystem: 'https://b.example.org/l'}
      ]
    });
    expect(result.errors).toEqual({});
  });

  it('asks for at least one mapping', () => {
    expect(validateHsloc({mappings: []}).missing).toContain('mappings');
  });
});
