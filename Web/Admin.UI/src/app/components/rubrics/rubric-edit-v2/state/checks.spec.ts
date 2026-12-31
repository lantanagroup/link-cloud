import { IRubricCheck, IRubricDefinition } from '../../../../interfaces/validation/rubric.interface';
import {
  checkChanged, checkProblems, checkTypes, duplicateCheck, isDuplicateId, matchModes, startCheck, weightProblem, withCheckType
} from './checks';

describe('check helpers', () => {
  const expression = (id: string): IRubricCheck =>
    ({ id, type: 'FHIRPATH', dimension: 'PLAUSIBILITY', severityOverride: 'ERROR', parameters: { expression: 'true' } });
  const definition: IRubricDefinition = {
    id: 'a.b', semver: '1.0.0', dimensions: ['CONFORMANCE', 'COMPLETENESS', 'PLAUSIBILITY'],
    scoringPolicy: { type: 'piqi-check-status', rollup: 'worst-of' },
    checks: [expression('first'), expression('second')]
  };

  it('offers the types the service supports, in the form order', () => {
    expect(checkTypes(null)).toContain('TERMINOLOGY');
    const settings = { checkTypes: [{ type: 'VALUESET', supported: true }, { type: 'FHIRPATH', supported: true }, { type: 'CUSTOM', supported: false }] } as never;
    expect(checkTypes(settings)).toEqual(['FHIRPATH', 'VALUESET']);
  });

  it('offers custom checks last, once the service has a plug-in loaded', () => {
    const settings = { checkTypes: [{ type: 'CUSTOM', supported: true }, { type: 'FHIRPATH', supported: true }] } as never;
    expect(checkTypes(settings)).toEqual(['FHIRPATH', 'CUSTOM']);
    expect(checkTypes(null)).not.toContain('CUSTOM');
    expect(withCheckType(expression('x'), 'CUSTOM', ['CONFORMANCE'], settings).parameters).toEqual({ customCheckId: '', path: '' });
  });

  it('offers the match modes the service lists, ANY first, and keeps one it has no words for', () => {
    expect(matchModes(null)).toEqual(['ANY', 'ALL']);
    expect(matchModes({ matchModes: ['ALL', 'ANY'] } as never)).toEqual(['ANY', 'ALL']);
    expect(matchModes({ matchModes: ['ALL', 'NONE'] } as never)).toEqual(['ALL', 'NONE']);
  });

  it('starts a check with a type whose dimension the rubric scores', () => {
    const check = startCheck(definition, null);
    expect(check.type).toBe('COMPLETENESS');
    expect(check.dimension).toBe('COMPLETENESS');
    expect(check.parameters).toEqual({ expression: '' });
  });

  it('switching type takes the dimension that type needs, and fresh settings', () => {
    const check = withCheckType(expression('x'), 'FHIR_CONFORMANCE', definition.dimensions, null);
    expect(check.dimension).toBe('CONFORMANCE');
    expect(check.parameters).toEqual({ profiles: [] });
    expect(withCheckType(expression('x'), 'FHIRPATH', definition.dimensions, null).dimension).toBe('PLAUSIBILITY');
  });

  it('gives a duplicate an id no other check has', () => {
    const checks = [expression('a'), expression('a-copy')];
    expect(duplicateCheck(checks[0], checks).id).toBe('a-copy-2');
    expect(duplicateCheck(checks[1], checks).id).toBe('a-copy-copy');
  });

  it('keeps counting past 99, so a duplicate never takes an id already in use', () => {
    const checks = [expression('a'), expression('a-copy'), ...Array.from({ length: 98 }, (_, i) => expression(`a-copy-${i + 2}`))];
    expect(duplicateCheck(checks[0], checks).id).toBe('a-copy-100');
  });

  it('finds a duplicate id against any other check, before or after, and says so once', () => {
    const before = checkProblems(expression('second'), 0, definition, null);
    expect(before.map(problem => problem.message)).toEqual(['Check id must be different. "second" is already used by check #2']);
    // the rubric's own rule flags this one too (the later of the two): still one message
    const after = checkProblems(expression('first'), 1, definition, null);
    expect(after.map(problem => problem.message)).toEqual(['Check id must be different. "first" is already used by check #1']);
    expect(after.every(isDuplicateId)).toBeTrue();
    expect(checkProblems(expression('third'), 2, definition, null)).toEqual([]);
  });

  it('asks for what a check needs, at its own place', () => {
    const empty: IRubricCheck = { id: '', type: 'FHIRPATH', dimension: 'PLAUSIBILITY', severityOverride: 'ERROR', parameters: { expression: '' } };
    const fields = checkProblems(empty, 2, definition, null).map(problem => problem.field);
    expect(fields).toEqual(['id', 'parameters.expression']);
  });

  it('checks the weight only for numeric scoring, against the range in the settings', () => {
    const ranged = { numericRanges: { weight: { min: 1, max: 100, wholeNumber: true } } } as never;
    expect(weightProblem(undefined, ranged)).toBeNull();
    expect(weightProblem(50, ranged)).toBeNull();
    expect(weightProblem(0, ranged)).toBe('Weight must be a whole number from 1 to 100');
    expect(weightProblem(2.5, ranged)).not.toBeNull();
    // the range comes only from the settings: without them the service judges the weight
    expect(weightProblem(0, null)).toBeNull();
    const heavy = { ...expression('third'), weight: 500 };
    expect(checkProblems(heavy, 2, definition, ranged)).toEqual([]);
    const numeric = { ...definition, scoringPolicy: { type: 'piqi-check-score' } };
    expect(checkProblems(heavy, 2, numeric, ranged).map(problem => problem.field)).toEqual(['weight']);
  });

  it('tells an edited copy from its saved check', () => {
    const saved = expression('a');
    expect(checkChanged(structuredClone(saved), saved)).toBeFalse();
    expect(checkChanged({ ...saved, enabled: false }, saved)).toBeTrue();
    expect(checkChanged(saved, undefined)).toBeTrue();
  });
});
