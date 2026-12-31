import {
  IRubricCheck,
  IRubricCheckParameters,
  IRubricDefinition,
  IRubricSettings,
  RubricCheckType,
  RubricDimension,
  RubricSeverity
} from '../../../../interfaces/validation/rubric.interface';
import {
  checkKind, customChecksSupported, DEFAULT_SEVERITIES, duplicateIdIssue, findIssues, FORM_CHECK_TYPES, issuesForCheck, IssueOptions,
  requiredDimension, RubricIssue
} from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { isNumericScoring, numericRanges, outOfRange, rangeProblem } from './scoring';

// What the V2 Checks card needs on top of the V1 rules in ../../rubric-draft.ts: which choices to offer,
// how a check starts, and what stops one open check from being saved into the draft.

/**
 * The check types to offer: those the service says it can run, in the form's order. CUSTOM comes last, and only
 * while the service lists it as supported (it does once a plug-in is loaded); without settings it is not offered.
 */
export function checkTypes(settings: IRubricSettings | null | undefined): RubricCheckType[] {
  const supported = settings?.checkTypes?.filter(type => type.supported).map(type => type.type);
  if (!supported?.length) {
    return FORM_CHECK_TYPES;
  }
  const offered = FORM_CHECK_TYPES.filter(type => supported.includes(type));
  return customChecksSupported(settings) ? [...offered, 'CUSTOM'] : offered;
}

/** What V2 asks of findIssues: it has fields for custom checks, so it judges them while the service can run one. */
export function issueOptions(settings: IRubricSettings | null | undefined): IssueOptions {
  return { customChecks: customChecksSupported(settings) };
}

const DEFAULT_MATCH_MODES = ['ANY', 'ALL'];

/**
 * How a value-set check may combine its conditions: the service's list, ANY first as in the mockup (it is also
 * what the service assumes when a check names none). A mode the form has no words for is still offered.
 */
export function matchModes(settings: IRubricSettings | null | undefined): string[] {
  const listed = settings?.matchModes?.length ? settings.matchModes : DEFAULT_MATCH_MODES;
  return [...DEFAULT_MATCH_MODES.filter(mode => listed.includes(mode)), ...listed.filter(mode => !DEFAULT_MATCH_MODES.includes(mode))];
}

export function severities(settings: IRubricSettings | null | undefined): RubricSeverity[] {
  return settings?.severities?.length ? settings.severities : DEFAULT_SEVERITIES;
}

/** The settings a check of this type starts with, so its fields have something to show. */
export function defaultParameters(type: RubricCheckType): IRubricCheckParameters {
  switch (checkKind({ type })) {
    case 'expression':
      return { expression: '' };
    case 'valueset':
      return { path: '', valueSet: '', system: '' };
    case 'conformance':
      return { profiles: [] };
    case 'terminology':
      return { validateCodings: false };
    case 'custom':
      return { customCheckId: '', path: '' };
    default:
      return {};
  }
}

/** The check after its type changes: the dimension that type needs (or the one it had), and fresh settings. */
export function withCheckType(check: IRubricCheck, type: RubricCheckType, dimensions: RubricDimension[], settings: IRubricSettings | null | undefined): IRubricCheck {
  const pinned = requiredDimension(type, settings);
  const dimension = pinned ?? (check.dimension && dimensions.includes(check.dimension) ? check.dimension : dimensions[0]);
  return { ...check, type, dimension, parameters: defaultParameters(type) };
}

/** A new check, of the first type whose dimension the rubric scores (as the mockup starts it). */
export function startCheck(definition: IRubricDefinition, settings: IRubricSettings | null | undefined): IRubricCheck {
  const types = checkTypes(settings);
  const type = types.find(candidate => {
    const pinned = requiredDimension(candidate, settings);
    return pinned && definition.dimensions.includes(pinned);
  }) ?? (types.includes('FHIRPATH') ? 'FHIRPATH' : types[0]);
  const check: IRubricCheck = { id: '', type, severityOverride: 'WARNING', enabled: true };
  return withCheckType(check, type, definition.dimensions, settings);
}

/** A copy placed after the original, with an id no other check has. */
export function duplicateCheck(check: IRubricCheck, all: IRubricCheck[]): IRubricCheck {
  const ids = new Set(all.map(other => other.id.trim()));
  const base = `${check.id.trim() || RUBRIC_V2_TEXT.checks.untitled}${RUBRIC_V2_TEXT.checks.copySuffix}`;
  let id = base;
  // no upper limit: the list is finite, so a free number is always found
  for (let n = 2; ids.has(id); n++) {
    id = `${base}-${n}`;
  }
  return { ...structuredClone(check), id };
}

/** What is wrong with a weight, or null. Only asked when the rubric is scored numerically; the range is the service's. */
export function weightProblem(weight: number | undefined, settings: IRubricSettings | null | undefined): string | null {
  const range = numericRanges(settings)?.weight;
  return weight === undefined || !range || !outOfRange(weight, range) ? null : rangeProblem(RUBRIC_V2_TEXT.checks.weightName, range);
}

/** The problem is that another check already has this id. */
export function isDuplicateId(problem: RubricIssue): boolean {
  return problem.kind === 'duplicate-id';
}

/**
 * What stops one open check from being saved into the draft: the V1 rules for that check, worked out as
 * if it were in place, plus a duplicate id against every other check and, for numeric scoring, the weight.
 * `index` is the check's place in the list, or the list's length for a new check.
 */
export function checkProblems(draft: IRubricCheck, index: number, definition: IRubricDefinition, settings: IRubricSettings | null | undefined): RubricIssue[] {
  const checks = [...definition.checks];
  checks.splice(index, index < checks.length ? 1 : 0, draft);
  // the rubric's own rule flags only the later of two checks with one id; this check is told whichever comes first,
  // once, naming the other check
  const problems = issuesForCheck(findIssues({ ...definition, checks }, settings, issueOptions(settings)), index).filter(issue => !isDuplicateId(issue));
  const id = draft.id.trim();
  const other = id ? checks.findIndex((check, at) => at !== index && check.id.trim() === id) : -1;
  if (other >= 0) {
    problems.push(duplicateIdIssue(id, other, index));
  }
  const weight = isNumericScoring(definition.scoringPolicy.type, settings) ? weightProblem(draft.weight, settings) : null;
  if (weight) {
    problems.push({ path: `checks[${id}].weight`, message: weight, field: 'weight', checkIndex: index });
  }
  return problems;
}

/** Whether an open check has edits that its saved copy does not. */
export function checkChanged(draft: IRubricCheck, saved: IRubricCheck | undefined): boolean {
  return !saved || JSON.stringify(draft) !== JSON.stringify(saved);
}
