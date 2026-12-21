import { IRubricDefinition } from '../../../../interfaces/validation/rubric.interface';
import { definitionKey, hasRollup, isNumericScoring, numericProblems, scoringTypes, toDraft, toSaved, withScoringType } from './scoring';

describe('scoring helpers', () => {
  const numeric = 'piqi-numeric-check-scorecard';

  it('offers the service\'s scoring types, or the known ones with numeric when its settings could not be read', () => {
    const settings = { scoringPolicies: [{ type: 'piqi-pass-fail', rollupRequired: false }, { type: numeric, rollupRequired: false }] };
    expect(scoringTypes(settings as never)).toEqual(['piqi-pass-fail', numeric]);
    expect(scoringTypes(null)).toContain(numeric);
    expect(scoringTypes(null)).toContain('piqi-dimension-scorecard');
    expect(isNumericScoring(numeric)).toBeTrue();
    expect(isNumericScoring('piqi-pass-fail')).toBeFalse();
  });

  it('has a roll-up for the scorecards, not for pass-fail or numeric', () => {
    expect(hasRollup('piqi-dimension-scorecard', null)).toBeTrue();
    expect(hasRollup('piqi-pass-fail', null)).toBeFalse();
    expect(hasRollup(numeric, null)).toBeFalse();
  });

  it('keeps only the fields the new type allows', () => {
    const scorecard = { type: 'piqi-dimension-scorecard', rollup: 'best-of' };
    expect(withScoringType(scorecard, 'piqi-check-scorecard', null)).toEqual({ type: 'piqi-check-scorecard', rollup: 'best-of' });
    expect(withScoringType(scorecard, 'piqi-pass-fail', null)).toEqual({ type: 'piqi-pass-fail' });
    expect(withScoringType({ type: 'piqi-pass-fail' }, 'piqi-check-scorecard', null)).toEqual({ type: 'piqi-check-scorecard', rollup: 'worst-of' });
    expect(withScoringType(scorecard, numeric, null))
      .toEqual({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 });
  });

  it('words what is wrong with numeric settings', () => {
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 })).toEqual([]);
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 60, acceptableWithWarnings: 70 }, warningCredit: 0.5 }))
      .toEqual(['With warnings must be lower than Acceptable']);
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.25 })).withContext('2 decimals, as the service allows').toEqual([]);
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.29 })).toEqual([]);
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.255 }).length).toBe(1);
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: Number.NaN }).length).toBe(1);
    expect(numericProblems({ type: 'piqi-pass-fail' })).toEqual([]);
  });

  it('gives the same key to definitions saved the same way, and keeps numeric settings', () => {
    const base: IRubricDefinition = {
      id: 'a.b', semver: '1.0.0', title: 'T', dimensions: ['CONFORMANCE'], checks: [],
      scoringPolicy: { type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 }
    };
    const draft = toDraft(base);
    expect(draft.scoringPolicy.thresholds).toEqual({ acceptable: 90, acceptableWithWarnings: 70 });
    expect(definitionKey(draft)).toBe(definitionKey(toDraft(base)));
    expect(definitionKey({ ...draft, scoringPolicy: { ...draft.scoringPolicy, warningCredit: 0.6 } })).not.toBe(definitionKey(draft));
  });

  describe('what Save draft sends', () => {
    const check = (id: string, weight?: number) => ({
      id, type: 'FHIRPATH' as const, dimension: 'CONFORMANCE' as const, severityOverride: 'ERROR' as const,
      parameters: { expression: 'true' }, ...(weight === undefined ? {} : { weight })
    });

    it('sends the thresholds, warning credit and check weights of a numeric rubric, with no roll-up', () => {
      const sent = toSaved({
        id: 'a.b', semver: '1.0.0', dimensions: ['CONFORMANCE'], checks: [check('c1', 5), check('c2')],
        scoringPolicy: { type: numeric, rollup: 'worst-of', thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.25 }
      });
      expect(sent.scoringPolicy).toEqual({ type: numeric, thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.25 });
      expect(sent.checks.map(c => c.weight)).toEqual([5, undefined]);
    });

    it('leaves them out for the other types, which the service refuses them on', () => {
      const sent = toSaved({
        id: 'a.b', semver: '1.0.0', dimensions: ['CONFORMANCE'], checks: [check('c1', 5)],
        scoringPolicy: { type: 'piqi-check-scorecard', rollup: 'worst-of', thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.25 }
      });
      expect(sent.scoringPolicy).toEqual({ type: 'piqi-check-scorecard', rollup: 'worst-of' });
      expect('weight' in sent.checks[0]).toBeFalse();
    });
  });
});
