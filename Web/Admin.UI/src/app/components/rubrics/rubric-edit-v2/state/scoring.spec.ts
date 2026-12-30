import { IRubricDefinition } from '../../../../interfaces/validation/rubric.interface';
import { definitionKey, hasRollup, isNumericScoring, numericIssues, numericProblems, scoringTypes, toDraft, toSaved, withScoringType } from './scoring';

describe('scoring helpers', () => {
  const numeric = 'piqi-check-score';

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
    expect(withScoringType(scorecard, numeric, null))
      .toEqual({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 });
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
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 })).toEqual([]);
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 60, acceptableWithWarnings: 70 }, warningCredit: 0.5 }))
      .toEqual(['With warnings must be lower than Acceptable']);
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.7 })).withContext('1 decimal, as the service allows').toEqual([]);
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.3 })).toEqual([]);
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.25 }))
      .toEqual(['Warning credit must be from 0 to 1, with at most one decimal']);
    expect(numericProblems({ type: numeric, thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: Number.NaN }).length).toBe(1);
    expect(numericProblems({ type: 'piqi-pass-fail' })).toEqual([]);
  });

  it('holds the thresholds to the service\'s lowest values: Acceptable from 2, With warnings from 1', () => {
    const policy = (acceptable: number, acceptableWithWarnings: number) =>
      ({ type: numeric, thresholds: { acceptable, acceptableWithWarnings }, warningCredit: 0.5 });
    expect(numericProblems(policy(2, 1))).toEqual([]);
    expect(numericProblems(policy(1, 0))).toEqual([
      'Acceptable must be a whole number from 2 to 100', 'With warnings must be a whole number from 1 to 100'
    ]);
  });

  it('puts each numeric problem on the field the service names, for the issues card', () => {
    expect(numericIssues({ type: numeric, thresholds: { acceptable: 60, acceptableWithWarnings: 70 }, warningCredit: 2 })).toEqual([
      { path: 'scoringPolicy.thresholds.acceptableWithWarnings', message: 'With warnings must be lower than Acceptable', field: 'scoringPolicy.thresholds.acceptableWithWarnings' },
      jasmine.objectContaining({ path: 'scoringPolicy.warningCredit', field: 'scoringPolicy.warningCredit' })
    ]);
    expect(numericIssues({ type: numeric, thresholds: { acceptable: 101, acceptableWithWarnings: 70 }, warningCredit: 0.5 }).map(issue => issue.path))
      .toEqual(['scoringPolicy.thresholds.acceptable']);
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
        scoringPolicy: { type: numeric, rollup: 'worst-of', thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 }
      });
      expect(sent.scoringPolicy).toEqual({ type: numeric, thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 });
      expect(sent.checks.map(c => c.weight)).withContext('a weight never touched is the 1 the form shows').toEqual([5, 1]);
    });

    it('does not count a missing weight as a change, since it is saved as 1 either way', () => {
      const policy = { type: numeric, thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 };
      const base = { id: 'a.b', semver: '1.0.0', dimensions: ['CONFORMANCE' as const], scoringPolicy: policy };
      expect(definitionKey({ ...base, checks: [check('c1')] })).toBe(definitionKey({ ...base, checks: [check('c1', 1)] }));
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
