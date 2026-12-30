import {
  IRubricDefinition, IRubricNumericDefaults, IRubricNumericRange, IRubricNumericRanges, IRubricScoringPolicy, IRubricSettings
} from '../../../../interfaces/validation/rubric.interface';
import { cleanDefinition, DEFAULT_ROLLUPS, DEFAULT_SCORING_POLICIES, normalizeDefinition, rollupRequired, RubricIssue } from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { isNumericScoring, NUMERIC_SCORING_TYPES } from '../../scoring-types';

// How the V2 editor handles a rubric's scoring policy, including the numeric types of the V8 mockup: thresholds and a
// warning credit on the policy, and a weight on each top-level check. The service refuses those fields on the other
// types, so they are sent only with a numeric type (toSaved).

export { isNumericScoring, NUMERIC_SCORING_TYPES } from '../../scoring-types';

/** What a numeric rubric uses where it gives no value, as the service's settings say; null without them. */
export function numericDefaults(settings: IRubricSettings | null | undefined): IRubricNumericDefaults | null {
  return settings?.numericScoringDefaults ?? null;
}

/** The values the numeric fields may take, as the service's settings say; null without them (nothing is checked). */
export function numericRanges(settings: IRubricSettings | null | undefined): IRubricNumericRanges | null {
  return settings?.numericRanges ?? null;
}

/** Whether a value falls outside what a numeric field may take. */
export function outOfRange(value: unknown, range: IRubricNumericRange): boolean {
  if (typeof value !== 'number' || !Number.isFinite(value) || value < range.min || value > range.max) {
    return true;
  }
  if (range.wholeNumber) {
    return !Number.isInteger(value);
  }
  if (range.maxDecimals == null) {
    return false;
  }
  // compared with a tolerance: 0.29 * 100 is 28.999999999999996
  const scale = 10 ** range.maxDecimals;
  return Math.abs(value * scale - Math.round(value * scale)) > 1e-9;
}

/** The problem with a value outside its range, in words: `name` is the field as the screen calls it. */
export function rangeProblem(name: string, range: IRubricNumericRange): string {
  return RUBRIC_V2_TEXT.numeric.outOfRange(name, range.min, range.max, range.wholeNumber ? null : range.maxDecimals ?? null);
}

/**
 * The definition as the service scores it: where a numeric rubric gives no thresholds, warning credit or check weight,
 * the service's defaults. Unchanged for other types, or without settings.
 */
export function withNumericDefaults(definition: IRubricDefinition, settings: IRubricSettings | null | undefined): IRubricDefinition {
  const defaults = numericDefaults(settings);
  const policy = definition.scoringPolicy;
  if (!defaults || !policy || !isNumericScoring(policy.type, settings)) {
    return definition;
  }
  return {
    ...definition,
    scoringPolicy: {
      ...policy,
      thresholds: policy.thresholds ?? { acceptable: defaults.acceptable, acceptableWithWarnings: defaults.acceptableWithWarnings },
      warningCredit: policy.warningCredit ?? defaults.warningCredit
    },
    checks: definition.checks.map(check => check.weight == null ? { ...check, weight: defaults.weight } : check)
  };
}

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
    // no roll-up: the thresholds and credit set before, or the service's defaults; none without its settings
    const defaults = numericDefaults(settings);
    const numeric: IRubricScoringPolicy = { type };
    const thresholds = policy.thresholds
      ?? (defaults ? { acceptable: defaults.acceptable, acceptableWithWarnings: defaults.acceptableWithWarnings } : undefined);
    const warningCredit = policy.warningCredit ?? defaults?.warningCredit;
    if (thresholds) {
      numeric.thresholds = thresholds;
    }
    if (warningCredit != null) {
      numeric.warningCredit = warningCredit;
    }
    return numeric;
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
  const ranges = numericRanges(settings);
  if (!ranges) {
    // the ranges come only from the service's settings; without them the editor is read-only anyway
    return issues;
  }
  const acceptable = policy.thresholds?.acceptable;
  const withWarnings = policy.thresholds?.acceptableWithWarnings;
  const acceptableBad = outOfRange(acceptable, ranges.acceptable);
  const withWarningsBad = outOfRange(withWarnings, ranges.acceptableWithWarnings);
  if (acceptableBad) {
    add('scoringPolicy.thresholds.acceptable', rangeProblem(text.acceptableName, ranges.acceptable));
  }
  if (withWarningsBad) {
    add('scoringPolicy.thresholds.acceptableWithWarnings', rangeProblem(text.withWarningsName, ranges.acceptableWithWarnings));
  }
  if (!acceptableBad && !withWarningsBad && (withWarnings as number) >= (acceptable as number)) {
    add('scoringPolicy.thresholds.acceptableWithWarnings', text.withWarningsLower);
  }
  if (outOfRange(policy.warningCredit, ranges.warningCredit)) {
    add('scoringPolicy.warningCredit', rangeProblem(text.creditName, ranges.warningCredit));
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
  // every check carries its weight: one the user never touched is the default the form shows, not left out. An emptied
  // box is NaN, which the weight check refuses before anything is sent. Without settings there is no default to send.
  const defaultWeight = numericDefaults(settings)?.weight;
  saved.checks = saved.checks.map((check, index) => {
    const weight = definition.checks[index].weight ?? defaultWeight;
    return weight === undefined ? check : { ...check, weight };
  });
  return saved;
}

/** Two definitions with the same key would be stored as the same thing: used to tell unsaved changes. */
export function definitionKey(definition: IRubricDefinition, settings?: IRubricSettings | null): string {
  return JSON.stringify(toSaved(definition, settings));
}
