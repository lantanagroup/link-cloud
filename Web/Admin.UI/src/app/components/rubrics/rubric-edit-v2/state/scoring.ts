import { IRubricDefinition, IRubricScoringPolicy, IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import { cleanDefinition, DEFAULT_ROLLUPS, DEFAULT_SCORING_POLICIES, normalizeDefinition, rollupRequired } from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

// How the V2 editor handles a rubric's scoring policy, including the numeric types of the V8 mockup.
// The numeric types are not accepted by the Validation service yet: they are offered only behind the
// rubricsV2.numericScoring flag, so a rubric the service would refuse cannot be built by accident.

export const NUMERIC_SCORING_TYPES = ['piqi-numeric-dimension-scorecard', 'piqi-numeric-check-scorecard'];
export const NUMERIC_DEFAULTS = { acceptable: 90, acceptableWithWarnings: 70, warningCredit: 0.5 };

export const isNumericScoring = (type?: string | null): boolean => !!type && type.startsWith('piqi-numeric-');

/** The scoring types to offer: the service's own, then the numeric ones when the flag is on. */
export function scoringTypes(settings: IRubricSettings | null | undefined, numericScoring: boolean): string[] {
  const fromService = (settings?.scoringPolicies?.length ? settings.scoringPolicies : DEFAULT_SCORING_POLICIES).map(policy => policy.type);
  return numericScoring ? [...fromService, ...NUMERIC_SCORING_TYPES.filter(type => !fromService.includes(type))] : fromService;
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
  if (typeof credit !== 'number' || !(credit >= 0 && credit <= 1) || Math.round(credit * 10) !== credit * 10) {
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

/** Two definitions with the same key would be stored as the same thing: used to tell unsaved changes. */
export function definitionKey(definition: IRubricDefinition): string {
  const { thresholds, warningCredit } = definition.scoringPolicy;
  const weights = definition.checks.map(check => check.weight ?? null);
  return JSON.stringify([cleanDefinition(definition), thresholds ?? null, warningCredit ?? null, weights]);
}
