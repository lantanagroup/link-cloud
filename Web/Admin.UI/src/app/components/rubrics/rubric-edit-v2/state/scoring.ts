import { IRubricDefinition, IRubricScoringPolicy, IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import { cleanDefinition, DEFAULT_ROLLUPS, DEFAULT_SCORING_POLICIES, normalizeDefinition, rollupRequired } from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

// How the V2 editor handles a rubric's scoring policy, including the numeric types of the V8 mockup: thresholds and a
// warning credit on the policy, and a weight on each top-level check. The service refuses those fields on the other
// types, so they are sent only with a numeric type (toSaved).

export const NUMERIC_SCORING_TYPES = ['piqi-numeric-dimension-scorecard', 'piqi-numeric-check-scorecard'];
export const NUMERIC_DEFAULTS = { acceptable: 90, acceptableWithWarnings: 70, warningCredit: 0.5 };

export const isNumericScoring = (type?: string | null): boolean => !!type && type.startsWith('piqi-numeric-');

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
  return !isNumericScoring(type) && rollupRequired(type, settings);
}

/**
 * The policy after switching to `type`, keeping only the fields that type allows: a numeric type has
 * thresholds and a warning credit (defaults filled in), pass-fail has nothing more, the others a roll-up.
 */
export function withScoringType(policy: IRubricScoringPolicy, type: string, settings: IRubricSettings | null | undefined): IRubricScoringPolicy {
  if (isNumericScoring(type)) {
    return {
      type,
      thresholds: policy.thresholds ?? { acceptable: NUMERIC_DEFAULTS.acceptable, acceptableWithWarnings: NUMERIC_DEFAULTS.acceptableWithWarnings },
      warningCredit: policy.warningCredit ?? NUMERIC_DEFAULTS.warningCredit
    };
  }
  if (!rollupRequired(type, settings)) {
    return { type };
  }
  const available = rollups(settings);
  const rollup = policy.rollup && available.includes(policy.rollup) ? policy.rollup
    : available.includes('worst-of') ? 'worst-of' : available[0];
  return { type, rollup };
}

/** What is wrong with a numeric policy's settings, worded for the form. Empty for other types. */
export function numericProblems(policy: IRubricScoringPolicy): string[] {
  if (!isNumericScoring(policy.type)) {
    return [];
  }
  const text = RUBRIC_V2_TEXT.numeric;
  const problems: string[] = [];
  const whole = (value: unknown): value is number => Number.isInteger(value) && (value as number) >= 0 && (value as number) <= 100;
  const acceptable = policy.thresholds?.acceptable;
  const withWarnings = policy.thresholds?.acceptableWithWarnings;
  if (!whole(acceptable)) {
    problems.push(text.acceptableRange);
  }
  if (!whole(withWarnings)) {
    problems.push(text.withWarningsRange);
  }
  if (whole(acceptable) && whole(withWarnings) && withWarnings >= acceptable) {
    problems.push(text.withWarningsLower);
  }
  const credit = policy.warningCredit;
  // at most 2 decimals, as the service allows (compared with a tolerance: 0.29 * 100 is 28.999999999999996)
  if (typeof credit !== 'number' || !(credit >= 0 && credit <= 1) || Math.abs(credit * 100 - Math.round(credit * 100)) > 1e-9) {
    problems.push(text.creditRange);
  }
  return problems;
}

/** A definition the editor can work on: the V1 normalizing, plus the numeric fields it does not know. */
export function toDraft(definition: IRubricDefinition): IRubricDefinition {
  const draft = normalizeDefinition(definition);
  const policy = definition.scoringPolicy;
  if (policy && isNumericScoring(policy.type)) {
    draft.scoringPolicy = { ...draft.scoringPolicy, thresholds: policy.thresholds, warningCredit: policy.warningCredit };
  }
  return draft;
}

/**
 * What Save draft sends: the V1 cleaning, plus the thresholds, warning credit and check weights it does not know.
 * Those go only with a numeric type, which has no roll-up; the service refuses them on the other types.
 */
export function toSaved(definition: IRubricDefinition): IRubricDefinition {
  const saved = cleanDefinition(definition);
  const policy = definition.scoringPolicy;
  if (!isNumericScoring(policy.type)) {
    return saved;
  }
  saved.scoringPolicy = { type: policy.type };
  if (policy.thresholds) {
    saved.scoringPolicy.thresholds = { ...policy.thresholds };
  }
  if (policy.warningCredit != null) {
    saved.scoringPolicy.warningCredit = policy.warningCredit;
  }
  saved.checks = saved.checks.map((check, index) => {
    const weight = definition.checks[index].weight;
    return weight == null ? check : { ...check, weight };
  });
  return saved;
}

/** Two definitions with the same key would be stored as the same thing: used to tell unsaved changes. */
export function definitionKey(definition: IRubricDefinition): string {
  return JSON.stringify(toSaved(definition));
}
