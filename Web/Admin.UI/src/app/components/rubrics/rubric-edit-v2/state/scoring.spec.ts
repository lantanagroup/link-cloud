import { IRubricDefinition, IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import {
  definitionKey, hasRollup, isNumericScoring, numericIssues, numericProblems, outOfRange, scoringTypes, toDraft, toSaved, withNumericDefaults,
  withScoringType
} from './scoring';

describe('scoring helpers', () => {
  const numeric = 'piqi-check-score';
  /** The numeric defaults and ranges as the service gives them in its settings (30 Dec). */
  const settings: IRubricSettings = {
    numericScoringDefaults: { acceptable: 90, acceptableWithWarnings: 70, warningCredit: 0.5, weight: 1 },
    numericRanges: {
      acceptable: { min: 2, max: 100, wholeNumber: true },
      acceptableWithWarnings: { min: 1, max: 100, wholeNumber: true },
      warningCredit: { min: 0, max: 1, wholeNumber: false, maxDecimals: 1 },
      weight: { min: 1, max: 100, wholeNumber: true }
    }
  } as IRubricSettings;

  it('offers the service\'s scoring types, or the known ones with numeric when its settings could not be read', () => {
    const settings = { scoringPolicies: [{ type: 'piqi-pass-fail', rollupRequired: false }, { type: numeric, rollupRequired: false }] };
    expect(scoringTypes(settings as never)).toEqual(['piqi-pass-fail', numeric]);
    expect(scoringTypes(null)).toContain(numeric);
    expect(scoringTypes(null)).toContain('piqi-dimension-status');
    expect(isNumericScoring(numeric)).toBeTrue();
    expect(isNumericScoring('piqi-pass-fail')).toBeFalse();
  });

  it('takes which types are numeric from the settings, and the known list when they do not say', () => {
    const settings = { scoringPolicies: [
      { type: 'piqi-check-score', rollupRequired: false, isNumeric: true },
      { type: 'new-points-type', rollupRequired: false, isNumeric: true },
      { type: 'piqi-dimension-score', rollupRequired: false, isNumeric: false },
      { type: 'piqi-pass-fail', rollupRequired: false }
    ] };
    expect(isNumericScoring('new-points-type', settings)).withContext('a type only the service knows').toBeTrue();
    expect(isNumericScoring('piqi-dimension-score', settings)).withContext('the service has the last word').toBeFalse();
    expect(isNumericScoring('piqi-pass-fail', settings)).toBeFalse();
    expect(isNumericScoring('piqi-dimension-score', null)).withContext('no settings: the known list').toBeTrue();
    expect(isNumericScoring('piqi-check-score', { scoringPolicies: [{ type: 'piqi-check-score' }] })).withContext('not said: the known list').toBeTrue();
    expect(isNumericScoring(null, settings)).toBeFalse();
  });

  it('has a roll-up for the scorecards, not for pass-fail or numeric', () => {
    expect(hasRollup('piqi-dimension-status', null)).toBeTrue();
    expect(hasRollup('piqi-pass-fail', null)).toBeFalse();
    expect(hasRollup(numeric, null)).toBeFalse();
  });

  it('keeps only the fields the new type allows', () => {
    const scorecard = { type: 'piqi-dimension-status', rollup: 'best-of' };
    expect(withScoringType(scorecard, 'piqi-check-status', null)).toEqual({ type: 'piqi-check-status', rollup: 'best-of' });
    expect(withScoringType(scorecard, 'piqi-pass-fail', null)).toEqual({ type: 'piqi-pass-fail' });
    expect(withScoringType({ type: 'piqi-pass-fail' }, 'piqi-check-status', null)).toEqual({ type: 'piqi-check-status', rollup: 'worst-of' });
    expect(withScoringType(scorecard, numeric, settings))
      .toEqual({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 });
  });

  it('takes the numeric defaults only from the settings: without them there are none to fill in', () => {
    expect(withScoringType({ type: 'piqi-pass-fail' }, numeric, null)).toEqual({ type: numeric });
    const own = { ...settings, numericScoringDefaults: { acceptable: 80, acceptableWithWarnings: 50, warningCredit: 0.2, weight: 3 } };
    expect(withScoringType({ type: 'piqi-pass-fail' }, numeric, own))
      .toEqual({ type: numeric, thresholds: { acceptable: 80, acceptableWithWarnings: 50 }, warningCredit: 0.2 });
  });

  it('fills in the service\'s defaults where a numeric definition leaves them out, and nothing for other types', () => {
    const definition: IRubricDefinition = {
      id: 'a.b', semver: '1.0.0', dimensions: ['CONFORMANCE'], scoringPolicy: { type: numeric },
      checks: [{ id: 'c1', type: 'FHIRPATH', dimension: 'CONFORMANCE', parameters: {} }, { id: 'c2', type: 'FHIRPATH', dimension: 'CONFORMANCE', weight: 4, parameters: {} }]
    };
    const filled = withNumericDefaults(definition, settings);
    expect(filled.scoringPolicy).toEqual({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 });
    expect(filled.checks.map(check => check.weight)).toEqual([1, 4]);
    expect(withNumericDefaults(definition, null)).toBe(definition);
    const passFail = { ...definition, scoringPolicy: { type: 'piqi-pass-fail' } };
    expect(withNumericDefaults(passFail, settings)).toBe(passFail);
  });

  it('tells a value outside a range: bounds, whole numbers and decimals', () => {
    const whole = { min: 1, max: 100, wholeNumber: true };
    const oneDecimal = { min: 0, max: 1, wholeNumber: false, maxDecimals: 1 };
    expect(outOfRange(1, whole)).toBeFalse();
    expect(outOfRange(100, whole)).toBeFalse();
    expect(outOfRange(0, whole)).toBeTrue();
    expect(outOfRange(101, whole)).toBeTrue();
    expect(outOfRange(2.5, whole)).toBeTrue();
    expect(outOfRange(0.3, oneDecimal)).withContext('0.3 * 10 is 2.9999999999999996').toBeFalse();
    expect(outOfRange(0.25, oneDecimal)).toBeTrue();
    expect(outOfRange(Number.NaN, oneDecimal)).toBeTrue();
    expect(outOfRange('0.5', oneDecimal)).toBeTrue();
    expect(outOfRange(0.123, { min: 0, max: 1, wholeNumber: false })).withContext('no decimal limit given').toBeFalse();
  });

  describe('switching away from numeric and back', () => {
    const ownSettings = { type: numeric, thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 };
    const rubric = (scoringPolicy: IRubricDefinition['scoringPolicy']): IRubricDefinition => ({
      id: 'a.b', semver: '1.0.0', dimensions: ['CONFORMANCE'], scoringPolicy,
      checks: [{ id: 'c1', type: 'FHIRPATH', dimension: 'CONFORMANCE', severityOverride: 'ERROR', weight: 4, parameters: { expression: 'true' } }]
    });

    it('brings back the thresholds and warning credit set before, not the defaults', () => {
      for (const other of ['piqi-dimension-status', 'piqi-pass-fail', 'piqi-dimension-score']) {
        const back = withScoringType(withScoringType(ownSettings, other, null), numeric, null);
        expect(back).withContext(other).toEqual(ownSettings);
      }
    });

    it('counts as no change once the saved type is picked again', () => {
      const away = withScoringType(ownSettings, 'piqi-dimension-status', null);
      expect(definitionKey(rubric(withScoringType(away, numeric, null)))).toBe(definitionKey(rubric(ownSettings)));
    });

    it('sends exactly what it sent before for the other type: no thresholds, no credit, no weights', () => {
      const away = withScoringType(ownSettings, 'piqi-dimension-status', null);
      expect(away.thresholds).withContext('kept in the draft').toEqual(ownSettings.thresholds);
      const sent = toSaved(rubric(away));
      expect(sent.scoringPolicy).toEqual({ type: 'piqi-dimension-status', rollup: 'worst-of' });
      expect('weight' in sent.checks[0]).toBeFalse();
      expect(definitionKey(rubric(away))).withContext('the kept settings do not count as a change either')
        .toBe(definitionKey(rubric({ type: 'piqi-dimension-status', rollup: 'worst-of' })));
    });
  });

  it('words what is wrong with numeric settings', () => {
    const policy = (acceptable: number, warningCredit: number) =>
      ({ type: numeric, thresholds: { acceptable, acceptableWithWarnings: 70 }, warningCredit });
    expect(numericProblems(policy(90, 0.5), settings)).toEqual([]);
    expect(numericProblems(policy(60, 0.5), settings)).toEqual(['With warnings must be lower than Acceptable']);
    expect(numericProblems(policy(90, 0.7), settings)).withContext('1 decimal, as the service allows').toEqual([]);
    expect(numericProblems(policy(90, 0.3), settings)).toEqual([]);
    expect(numericProblems(policy(90, 0.25), settings)).toEqual(['Warning credit must be from 0 to 1, with at most 1 decimal']);
    expect(numericProblems(policy(90, Number.NaN), settings).length).toBe(1);
    expect(numericProblems({ type: 'piqi-pass-fail' }, settings)).toEqual([]);
  });

  it('takes the ranges from the settings, and checks none without them', () => {
    const twoDecimals = { ...settings, numericRanges: { ...settings.numericRanges!, warningCredit: { min: 0, max: 1, wholeNumber: false, maxDecimals: 2 } } };
    const policy = { type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.25 };
    expect(numericProblems(policy, twoDecimals)).toEqual([]);
    expect(numericProblems({ ...policy, warningCredit: 0.255 }, twoDecimals)).toEqual(['Warning credit must be from 0 to 1, with at most 2 decimals']);
    expect(numericProblems({ ...policy, warningCredit: 7 }, null)).withContext('the service judges it on save').toEqual([]);
  });

  it('holds the thresholds to the service\'s lowest values: Acceptable from 2, With warnings from 1', () => {
    const policy = (acceptable: number, acceptableWithWarnings: number) =>
      ({ type: numeric, thresholds: { acceptable, acceptableWithWarnings }, warningCredit: 0.5 });
    expect(numericProblems(policy(2, 1), settings)).toEqual([]);
    expect(numericProblems(policy(1, 0), settings)).toEqual([
      'Acceptable must be a whole number from 2 to 100', 'With warnings must be a whole number from 1 to 100'
    ]);
  });

  it('puts each numeric problem on the field the service names, for the issues card', () => {
    expect(numericIssues({ type: numeric, thresholds: { acceptable: 60, acceptableWithWarnings: 70 }, warningCredit: 2 }, settings)).toEqual([
      { path: 'scoringPolicy.thresholds.acceptableWithWarnings', message: 'With warnings must be lower than Acceptable', field: 'scoringPolicy.thresholds.acceptableWithWarnings' },
      jasmine.objectContaining({ path: 'scoringPolicy.warningCredit', field: 'scoringPolicy.warningCredit' })
    ]);
    expect(numericIssues({ type: numeric, thresholds: { acceptable: 101, acceptableWithWarnings: 70 }, warningCredit: 0.5 }, settings).map(issue => issue.path))
      .toEqual(['scoringPolicy.thresholds.acceptable']);
  });

  it('gives the same key to definitions saved the same way, and keeps numeric settings', () => {
    const base: IRubricDefinition = {
      id: 'a.b', semver: '1.0.0', description: 'T', dimensions: ['CONFORMANCE'], checks: [],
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
        scoringPolicy: { type: numeric, rollup: 'worst-of', thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 }
      }, settings);
      expect(sent.scoringPolicy).toEqual({ type: numeric, thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 });
      expect(sent.checks.map(c => c.weight)).withContext('a weight never touched is the default the form shows').toEqual([5, 1]);
    });

    it('sends no weight for an untouched check when there are no settings to give the default', () => {
      const sent = toSaved({
        id: 'a.b', semver: '1.0.0', dimensions: ['CONFORMANCE'], checks: [check('c1', 5), check('c2')],
        scoringPolicy: { type: numeric, thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 }
      });
      expect(sent.checks.map(c => c.weight)).toEqual([5, undefined]);
      expect('weight' in sent.checks[1]).toBeFalse();
    });

    it('does not count a missing weight as a change, since it is saved as the default either way', () => {
      const policy = { type: numeric, thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 };
      const base = { id: 'a.b', semver: '1.0.0', dimensions: ['CONFORMANCE' as const], scoringPolicy: policy };
      expect(definitionKey({ ...base, checks: [check('c1')] }, settings)).toBe(definitionKey({ ...base, checks: [check('c1', 1)] }, settings));
    });

    it('leaves them out for the other types, which the service refuses them on', () => {
      const sent = toSaved({
        id: 'a.b', semver: '1.0.0', dimensions: ['CONFORMANCE'], checks: [check('c1', 5)],
        scoringPolicy: { type: 'piqi-check-status', rollup: 'worst-of', thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 }
      });
      expect(sent.scoringPolicy).toEqual({ type: 'piqi-check-status', rollup: 'worst-of' });
      expect('weight' in sent.checks[0]).toBeFalse();
    });
  });
});
