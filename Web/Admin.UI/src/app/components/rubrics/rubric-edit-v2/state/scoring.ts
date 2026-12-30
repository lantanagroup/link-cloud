import { IRubricDefinition, IRubricScoringPolicy, IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import { cleanDefinition, DEFAULT_ROLLUPS, DEFAULT_SCORING_POLICIES, normalizeDefinition, rollupRequired, RubricIssue } from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { isNumericScoring, NUMERIC_SCORING_TYPES } from '../../scoring-types';

// How the V2 editor handles a rubric's scoring policy, including the numeric types of the V8 mockup: thresholds and a
// warning credit on the policy, and a weight on each top-level check. The service refuses those fields on the other
// types, so they are sent only with a numeric type (toSaved).

export { isNumericScoring, NUMERIC_SCORING_TYPES } from '../../scoring-types';
export const NUMERIC_DEFAULTS = { acceptable: 90, acceptableWithWarnings: 70, warningCredit: 0.5, weight: 1 };

/**
 * The service's limits on a numeric policy (ScoringPolicyValidator). With warnings must stay below Acceptable, so
 * Acceptable starts one higher. Not in $settings yet: listed in API gap 17, to come from there once it is.
 */
export const NUMERIC_LIMITS = { acceptableMin: 2, withWarningsMin: 1, thresholdMax: 100, creditDecimals: 1 };

/** The scoring types to offer: the service's, or when its settings could not be read, the known ones. */
export function scoringTypes(settings: IRubricSettings | null | undefined): string[] {
  if (settings?.scoringPolicies?.length) {
    return settings.scoringPolicies.map(policy => policy.type);
  }
  const known = DEFAULT_SCORING_POLICIES.map(policy => policy.type);
  return [...known, ...NUMERIC_SCORING_TYPES.filter(type => !known.includes(type))];
}

export function rollups(settings: IRubricSettings | null | undefined): string[] {
  return settings?.rollups?.length ? settings.rollups : DEFAULT_ROLLUPS;
}

/** Whether "combined using" (a roll-up) is shown for this type. Numeric types have none. */
export function hasRollup(type: string, settings: IRubricSettings | null | undefined): boolean {
  return !isNumericScoring(type, settings) && rollupRequired(type, settings);
}

/**
 * The policy after switching to `type`: a numeric type has thresholds and a warning credit (defaults filled in),
 * pass-fail has nothing more, the others a roll-up. The numeric settings are kept in the draft while another type
 * is picked, as check weights are, so switching back restores them; toSaved leaves them out of what is sent (and so
 * out of the unsaved-changes key) for any type that is not numeric.
 */
export function withScoringType(policy: IRubricScoringPolicy, type: string, settings: IRubricSettings | null | undefined): IRubricScoringPolicy {
  if (isNumericScoring(type, settings)) {
    return {
      type,
      thresholds: policy.thresholds ?? { acceptable: NUMERIC_DEFAULTS.acceptable, acceptableWithWarnings: NUMERIC_DEFAULTS.acceptableWithWarnings },
      warningCredit: policy.warningCredit ?? NUMERIC_DEFAULTS.warningCredit
    };
  }
  const kept: Partial<IRubricScoringPolicy> = {};
  if (policy.thresholds) {
    kept.thresholds = policy.thresholds;
  }
  if (policy.warningCredit != null) {
    kept.warningCredit = policy.warningCredit;
  }
  if (!rollupRequired(type, settings)) {
    return { type, ...kept };
  }
  const available = rollups(settings);
  const rollup = policy.rollup && available.includes(policy.rollup) ? policy.rollup
    : available.includes('worst-of') ? 'worst-of' : available[0];
  return { type, rollup, ...kept };
}

/**
 * What is wrong with a numeric policy's settings, as issues on the fields the service names, so they join the
 * editor's one list of issues (the issues card, its count, Save draft and Publish). Empty for other types.
 */
export function numericIssues(policy: IRubricScoringPolicy, settings?: IRubricSettings | null): RubricIssue[] {
  if (!isNumericScoring(policy.type, settings)) {
    return [];
  }
  const text = RUBRIC_V2_TEXT.numeric;
  const issues: RubricIssue[] = [];
  const add = (path: string, message: string) => issues.push({ path, message, field: path });
  const { acceptableMin, withWarningsMin, thresholdMax, creditDecimals } = NUMERIC_LIMITS;
  const whole = (value: unknown, min: number): value is number =>
    Number.isInteger(value) && (value as number) >= min && (value as number) <= thresholdMax;
  const acceptable = policy.thresholds?.acceptable;
  const withWarnings = policy.thresholds?.acceptableWithWarnings;
  if (!whole(acceptable, acceptableMin)) {
    add('scoringPolicy.thresholds.acceptable', text.acceptableRange(acceptableMin, thresholdMax));
  }
  if (!whole(withWarnings, withWarningsMin)) {
    add('scoringPolicy.thresholds.acceptableWithWarnings', text.withWarningsRange(withWarningsMin, thresholdMax));
  }
  if (whole(acceptable, acceptableMin) && whole(withWarnings, withWarningsMin) && withWarnings >= acceptable) {
    add('scoringPolicy.thresholds.acceptableWithWarnings', text.withWarningsLower);
  }
  const credit = policy.warningCredit;
  // at most the decimals the service allows (compared with a tolerance: 0.29 * 100 is 28.999999999999996)
  const scale = 10 ** creditDecimals;
  if (typeof credit !== 'number' || !(credit >= 0 && credit <= 1) || Math.abs(credit * scale - Math.round(credit * scale)) > 1e-9) {
    add('scoringPolicy.warningCredit', text.creditRange);
  }
  return issues;
}

/** The same problems as words, for the numeric settings box to show under itself. */
export function numericProblems(policy: IRubricScoringPolicy, settings?: IRubricSettings | null): string[] {
  return numericIssues(policy, settings).map(issue => issue.message);
}

/** A definition the editor can work on: the V1 normalizing, plus the numeric fields it does not know. */
export function toDraft(definition: IRubricDefinition, settings?: IRubricSettings | null): IRubricDefinition {
  const draft = normalizeDefinition(definition);
  const policy = definition.scoringPolicy;
  if (policy && isNumericScoring(policy.type, settings)) {
    draft.scoringPolicy = { ...draft.scoringPolicy, thresholds: policy.thresholds, warningCredit: policy.warningCredit };
  }
  return draft;
}

/**
 * What Save draft sends: the V1 cleaning, plus the thresholds, warning credit and check weights it does not know.
 * Those go only with a numeric type, which has no roll-up; the service refuses them on the other types.
 */
export function toSaved(definition: IRubricDefinition, settings?: IRubricSettings | null): IRubricDefinition {
  const saved = cleanDefinition(definition);
  const policy = definition.scoringPolicy;
  if (!isNumericScoring(policy.type, settings)) {
    return saved;
  }
  saved.scoringPolicy = { type: policy.type };
  if (policy.thresholds) {
    saved.scoringPolicy.thresholds = { ...policy.thresholds };
  }
  if (policy.warningCredit != null) {
    saved.scoringPolicy.warningCredit = policy.warningCredit;
  }
  // every check carries its weight: one the user never touched is the 1 the form shows, not left out. An emptied box
  // is NaN, which the weight check refuses before anything is sent.
  saved.checks = saved.checks.map((check, index) => ({ ...check, weight: definition.checks[index].weight ?? NUMERIC_DEFAULTS.weight }));
  return saved;
}

/** Two definitions with the same key would be stored as the same thing: used to tell unsaved changes. */
export function definitionKey(definition: IRubricDefinition, settings?: IRubricSettings | null): string {
  return JSON.stringify(toSaved(definition, settings));
}
