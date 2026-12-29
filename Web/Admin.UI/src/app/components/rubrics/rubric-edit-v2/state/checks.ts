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
  checkKind, customChecksSupported, DEFAULT_SEVERITIES, findIssues, FORM_CHECK_TYPES, issuesForCheck, IssueOptions, requiredDimension,
  RubricIssue
} from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { isNumericScoring } from './scoring';

// What the V2 Checks card needs on top of the V1 rules in ../../rubric-draft.ts: which choices to offer,
// how a check starts, and what stops one open check from being saved into the draft.

/** Nesting allowed in a value-set check that combines conditions, when the service's settings are missing. */
export const DEFAULT_MAX_DEPTH = 5;
const MAX_DUPLICATE_SUFFIX = 99;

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
  for (let n = 2; ids.has(id) && n <= MAX_DUPLICATE_SUFFIX; n++) {
    id = `${base}-${n}`;
  }
  return { ...structuredClone(check), id };
}

/** What is wrong with a weight, or null. Only asked when the rubric is scored numerically. */
export function weightProblem(weight: number | undefined): string | null {
  return weight === undefined || (Number.isInteger(weight) && weight >= 1 && weight <= 100) ? null : RUBRIC_V2_TEXT.checks.weightRange;
}

/** How a problem about an id used by another check starts. */
export const DUPLICATE_ID_TEXT = 'Another check already has the id';

/** The problem is that another check already has this id. */
export function isDuplicateId(problem: RubricIssue): boolean {
  return problem.message.startsWith(DUPLICATE_ID_TEXT);
}

/**
 * What stops one open check from being saved into the draft: the V1 rules for that check, worked out as
 * if it were in place, plus a duplicate id against every other check and, for numeric scoring, the weight.
 * `index` is the check's place in the list, or the list's length for a new check.
 */
export function checkProblems(draft: IRubricCheck, index: number, definition: IRubricDefinition, settings: IRubricSettings | null | undefined): RubricIssue[] {
  const checks = [...definition.checks];
  checks.splice(index, index < checks.length ? 1 : 0, draft);
  const problems = issuesForCheck(findIssues({ ...definition, checks }, settings, issueOptions(settings)), index).filter(issue => !isDuplicateId(issue));
  const id = draft.id.trim();
  if (id && checks.some((other, at) => at !== index && other.id.trim() === id)) {
    problems.push({ path: `checks[${id}]`, message: `${DUPLICATE_ID_TEXT} "${id}".`, field: 'id', checkIndex: index });
  }
  const weight = isNumericScoring(definition.scoringPolicy.type, settings) ? weightProblem(draft.weight) : null;
  if (weight) {
    problems.push({ path: `checks[${id}].weight`, message: weight, field: 'weight', checkIndex: index });
  }
  return problems;
}

/** Whether an open check has edits that its saved copy does not. */
export function checkChanged(draft: IRubricCheck, saved: IRubricCheck | undefined): boolean {
  return !saved || JSON.stringify(draft) !== JSON.stringify(saved);
}
