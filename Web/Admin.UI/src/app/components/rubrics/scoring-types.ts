// The Validation service's scoring policy types (ScoringPolicyType.java), named once. Screens, labels and tests use
// these constants, never the strings, so a rename on the service is a change here alone. No imports: the text
// constants use it too.

export const SCORING_TYPES = {
  /** A status per dimension, combined by a roll-up. */
  dimensionStatus: 'piqi-dimension-status',
  /** A status per check, combined by a roll-up. */
  checkStatus: 'piqi-check-status',
  /** One pass or fail for the whole rubric. */
  passFail: 'piqi-pass-fail',
  /** A 0 to 100 score, broken down by dimension. */
  dimensionScore: 'piqi-dimension-score',
  /** A 0 to 100 score, broken down by check. */
  checkScore: 'piqi-check-score'
} as const;

/**
 * The types scored with points: thresholds and a warning credit on the policy, a weight on each check. $settings says
 * so per type (isNumeric); this list is the fallback for when the settings could not be read or do not say.
 */
export const NUMERIC_SCORING_TYPES: readonly string[] = [SCORING_TYPES.dimensionScore, SCORING_TYPES.checkScore];

/** The part of the service's settings that says which types are numeric (typed here: this file imports nothing). */
interface NumericFlags {
  scoringPolicies?: { type: string; isNumeric?: boolean }[] | null;
}

/** Whether a type is scored with points: as the settings say, or by the known list when they do not. */
export const isNumericScoring = (type?: string | null, settings?: NumericFlags | null): boolean => {
  if (!type) {
    return false;
  }
  // undefined when the settings could not be read or do not mention this type: then the known list decides
  const numericInSettings = settings?.scoringPolicies?.find(policy => policy.type === type)?.isNumeric;
  return numericInSettings ?? NUMERIC_SCORING_TYPES.includes(type);
};

/** Whether the result is broken down by dimension (otherwise by check, or not at all for pass-fail). */
export const scoresByDimension = (type?: string | null): boolean =>
  type === SCORING_TYPES.dimensionStatus || type === SCORING_TYPES.dimensionScore;
