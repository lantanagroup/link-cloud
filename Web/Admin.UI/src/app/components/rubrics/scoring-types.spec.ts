import { isNumericScoring, NUMERIC_SCORING_TYPES, SCORING_TYPES, scoresByDimension } from './scoring-types';

describe('scoring types', () => {
  it('names the types the service accepts', () => {
    // the slugs of ScoringPolicyType.java: a rename there must be made here too
    expect(Object.values(SCORING_TYPES)).toEqual([
      'piqi-dimension-status', 'piqi-check-status', 'piqi-pass-fail', 'piqi-dimension-score', 'piqi-check-score'
    ]);
  });

  it('scores the two score types with points, and no other', () => {
    expect(NUMERIC_SCORING_TYPES).toEqual(['piqi-dimension-score', 'piqi-check-score']);
    expect(isNumericScoring('piqi-check-score')).toBeTrue();
    expect(isNumericScoring('piqi-dimension-status')).toBeFalse();
    expect(isNumericScoring('piqi-pass-fail')).toBeFalse();
    // the names before the rename are not numeric any more
    expect(isNumericScoring('piqi-numeric-check-scorecard')).toBeFalse();
    expect(isNumericScoring(undefined)).toBeFalse();
  });

  it('breaks down by dimension for the two dimension types', () => {
    expect(scoresByDimension('piqi-dimension-status')).toBeTrue();
    expect(scoresByDimension('piqi-dimension-score')).toBeTrue();
    expect(scoresByDimension('piqi-check-status')).toBeFalse();
    expect(scoresByDimension('piqi-check-score')).toBeFalse();
    expect(scoresByDimension('piqi-pass-fail')).toBeFalse();
  });
});
