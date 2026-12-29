import {
  IRubricCheck,
  IRubricCheckParameters,
  IRubricDefinition,
  IRubricSettings,
  RubricCheckType,
  RubricDimension,
  RubricSeverity
} from '../../interfaces/validation/rubric.interface';
import { orderedChecks } from './rubric-display';
import { SCORING_TYPES } from './scoring-types';

// What the draft editor and the import know about a rubric definition without asking the service: how to
// start one, how to number its next version, what the service will refuse, and how to send it. The service
// has the last word on all of it; this is here so most mistakes are caught while typing, on the field.

// ------------------------------------------------------------------------------------------------
// What the service accepts, for when its settings could not be read. Its own answer is used when there is one.

export const DEFAULT_DIMENSIONS: RubricDimension[] = ['CONFORMANCE', 'TERMINOLOGY', 'COMPLETENESS', 'PLAUSIBILITY', 'CURRENCY'];
export const DEFAULT_SEVERITIES: RubricSeverity[] = ['ERROR', 'WARNING', 'INFORMATION'];
export const DEFAULT_ROLLUPS = ['worst-of', 'best-of', 'pass-fail', 'majority', 'all-must-pass'];
export const DEFAULT_SCORING_POLICIES: { type: string; rollupRequired: boolean }[] = [
  { type: SCORING_TYPES.dimensionStatus, rollupRequired: true },
  { type: SCORING_TYPES.checkStatus, rollupRequired: true },
  { type: SCORING_TYPES.passFail, rollupRequired: false }
];

/** The dimension a check of each type must use. A type that is absent may use any the rubric declares. */
const DEFAULT_REQUIRED_DIMENSION: Partial<Record<RubricCheckType, RubricDimension>> = {
  FHIR_CONFORMANCE: 'CONFORMANCE',
  TERMINOLOGY: 'TERMINOLOGY',
  VALUESET: 'TERMINOLOGY',
  COMPLETENESS: 'COMPLETENESS',
  PLAUSIBILITY: 'PLAUSIBILITY',
  CURRENCY: 'CURRENCY'
};

const DEFAULT_LIMITS = {
  maxChecks: 200,
  maxProfiles: 20,
  maxCombinatorChecks: 20,
  maxApplicableContextEntries: 50
};

const MAX_ID = 128;
const MAX_TITLE = 256;
const MAX_OWNER = 128;
const MAX_SEMVER = 32;
const MAX_CODE = 128;
const MAX_REGEX = 512;
const MAX_WORKFLOW_TAG = 128;
const RUBRIC_ID_PATTERN = /^[a-z0-9]+([.-][a-z0-9]+)*$/;
const SEMVER_PATTERN = /^\d+\.\d+\.\d+$/;
// A part with a leading zero (01.0.0, 1.01.0): the service strips the zeros, so it would save another number.
const SEMVER_LEADING_ZERO = /(^|\.)0\d/;
// An absolute URI, optionally followed by |version: what the service calls a canonical URL.
const CANONICAL_PATTERN = /^[A-Za-z][A-Za-z0-9+.-]*:[^\s|]+(\|\S+)?$/;

/** The check types the form can create. CUSTOM is left out: the engine cannot run one yet. */
export const FORM_CHECK_TYPES: RubricCheckType[] =
  ['FHIRPATH', 'COMPLETENESS', 'PLAUSIBILITY', 'CURRENCY', 'VALUESET', 'FHIR_CONFORMANCE', 'TERMINOLOGY'];

/** The types whose one setting that matters is a FHIRPath expression. */
const EXPRESSION_TYPES: RubricCheckType[] = ['FHIRPATH', 'COMPLETENESS', 'PLAUSIBILITY', 'CURRENCY'];

// ------------------------------------------------------------------------------------------------
// Checks

/** Which form a check's settings take. */
export type RubricCheckKind = 'expression' | 'valueset' | 'combined' | 'conformance' | 'terminology' | 'custom';

export function checkKind(check: Pick<IRubricCheck, 'type' | 'parameters'>): RubricCheckKind {
  if (EXPRESSION_TYPES.includes(check.type)) {
    return 'expression';
  }
  switch (check.type) {
    case 'VALUESET':
      return Array.isArray(check.parameters?.checks) ? 'combined' : 'valueset';
    case 'FHIR_CONFORMANCE':
      return 'conformance';
    case 'TERMINOLOGY':
      return 'terminology';
    default:
      return 'custom';
  }
}

/** The service has a custom check plug-in loaded, so it lists CUSTOM as supported and a form may edit one. */
export function customChecksSupported(settings: IRubricSettings | null | undefined): boolean {
  return !!settings?.checkTypes?.some(type => type.type === 'CUSTOM' && type.supported);
}

/**
 * Why the form cannot edit a check, or null when it can. A check it cannot edit is shown read-only and
 * sent back exactly as it came, so opening and saving a rubric never loses what the form does not cover.
 * Custom checks are editable only by a form that has fields for them, and only while the service can run one.
 */
export function readOnlyReason(check: IRubricCheck, customEditable = false): string | null {
  const kind = checkKind(check);
  if (kind === 'custom' && !customEditable) {
    return 'Custom checks cannot be edited here.';
  }
  if (kind === 'combined') {
    const children = check.parameters?.checks ?? [];
    if (children.some(child => checkKind(child) === 'combined')) {
      return 'This check combines checks that are themselves combined. Checks nested this deep cannot be edited here.';
    }
    if (!customEditable && children.some(child => checkKind(child) === 'custom')) {
      return 'This check combines a custom check, which cannot be edited here.';
    }
  }
  return null;
}

/** The dimension a check of this type must use, or null when it may use any the rubric declares. */
export function requiredDimension(type: RubricCheckType, settings?: IRubricSettings | null): RubricDimension | null {
  const described = settings?.checkTypes?.find(setting => setting.type === type);
  if (described) {
    return described.dimension ?? null;
  }
  return DEFAULT_REQUIRED_DIMENSION[type] ?? null;
}

/** A check to start from, of a type and with the dimension that type needs. */
export function newCheck(type: RubricCheckType, definition: IRubricDefinition, settings?: IRubricSettings | null): IRubricCheck {
  return {
    id: '',
    type,
    dimension: requiredDimension(type, settings) ?? definition.dimensions[0],
    severityOverride: 'ERROR',
    enabled: true,
    parameters: {}
  };
}

// ------------------------------------------------------------------------------------------------
// Definitions

/** The version every new rubric starts at. */
export const FIRST_SEMVER = '1.0.0';

/** An empty definition for a new rubric. */
export function newDefinition(): IRubricDefinition {
  return {
    id: '',
    semver: FIRST_SEMVER,
    title: '',
    owner: '',
    dimensions: ['CONFORMANCE'],
    scoringPolicy: { type: SCORING_TYPES.dimensionStatus, rollup: 'worst-of' },
    checks: []
  };
}

/** A copy that shares nothing with the original, so editing it leaves the original as it was. */
export function cloneDefinition(definition: IRubricDefinition): IRubricDefinition {
  return JSON.parse(JSON.stringify(definition));
}

/**
 * A copy of a definition the editor can work on, whatever shape it arrived in, with its checks in the order
 * they run. What the service reads back
 * from pasted or imported text is returned even when it is invalid, so any part of it can be missing or null
 * (`{"id": "piqi.core", "semver": "1.2.0"}` has no checks, dimensions or scoring policy). Each is given an
 * empty value here, so the form shows what is missing as issues instead of failing on it.
 */
export function normalizeDefinition(definition: IRubricDefinition): IRubricDefinition {
  const source = (isObject(definition) ? cloneDefinition(definition) : {}) as Partial<Record<keyof IRubricDefinition, unknown>>;
  const policy = isObject(source.scoringPolicy) ? source.scoringPolicy as Partial<Record<string, unknown>> : {};
  const normalized: IRubricDefinition = {
    ...(source as object),
    id: textOf(source.id),
    semver: textOf(source.semver),
    title: textOf(source.title),
    owner: textOf(source.owner),
    dimensions: listOf(source.dimensions).filter(isText) as RubricDimension[],
    scoringPolicy: { type: textOf(policy['type']) },
    // in the order they run, which saving keeps: the save numbers each check by its place in the list
    checks: orderedChecks({ checks: listOf(source.checks).filter(isObject).map(normalizeCheck) } as IRubricDefinition)
  };
  if (isText(policy['rollup'])) {
    normalized.scoringPolicy.rollup = policy['rollup'];
  }
  if (isObject(source.applicableContext)) {
    const context = source.applicableContext as Record<string, unknown>;
    normalized.applicableContext = {};
    if (context['fhirResources'] != null) {
      normalized.applicableContext.fhirResources = listOf(context['fhirResources']).filter(isText);
    }
    if (context['workflowTags'] != null) {
      normalized.applicableContext.workflowTags = listOf(context['workflowTags']).filter(isText);
    }
  } else {
    delete normalized.applicableContext;
  }
  return normalized;
}

function normalizeCheck(check: object): IRubricCheck {
  const source = check as Record<string, unknown>;
  const normalized = { ...source, id: textOf(source['id']) } as IRubricCheck;
  for (const key of ['dimension', 'severityOverride', 'ordinal', 'enabled'] as const) {
    if (source[key] == null) {
      delete normalized[key];
    }
  }
  if (!isObject(source['parameters'])) {
    delete normalized.parameters;
    return normalized;
  }
  const parameters = { ...(source['parameters'] as IRubricCheckParameters) };
  if (parameters.profiles == null) {
    delete parameters.profiles;
  } else {
    parameters.profiles = listOf(parameters.profiles).filter(isText);
  }
  if (parameters.checks !== undefined) {
    // null is read as a combined check with nothing in it yet, since a single value-set check never has the key
    parameters.checks = listOf(parameters.checks).filter(isObject).map(normalizeCheck);
  }
  normalized.parameters = parameters;
  return normalized;
}

function isObject(value: unknown): value is object {
  return !!value && typeof value === 'object' && !Array.isArray(value);
}

function isText(value: unknown): value is string {
  return typeof value === 'string';
}

function textOf(value: unknown): string {
  return typeof value === 'string' ? value : '';
}

function listOf(value: unknown): unknown[] {
  return Array.isArray(value) ? value : [];
}

/**
 * The definition as it is sent to the service: text trimmed, what is empty left out (the service refuses
 * an empty list where it accepts none at all), no roll-up for a policy that has none, and each check
 * numbered by its place in the list, which is the order the checks run in.
 */
export function cleanDefinition(definition: IRubricDefinition): IRubricDefinition {
  const cleaned: IRubricDefinition = {
    id: definition.id.trim(),
    semver: definition.semver.trim(),
    dimensions: [...definition.dimensions],
    scoringPolicy: { type: definition.scoringPolicy.type },
    checks: definition.checks.map((check, index) => cleanCheck(check, index + 1))
  };
  if (definition.title?.trim()) {
    cleaned.title = definition.title.trim();
  }
  if (definition.owner?.trim()) {
    cleaned.owner = definition.owner.trim();
  }
  if (definition.scoringPolicy.rollup && rollupRequired(definition.scoringPolicy.type)) {
    cleaned.scoringPolicy.rollup = definition.scoringPolicy.rollup;
  }

  const resources = trimmedList(definition.applicableContext?.fhirResources);
  const tags = trimmedList(definition.applicableContext?.workflowTags);
  if (resources.length || tags.length) {
    cleaned.applicableContext = {};
    if (resources.length) {
      cleaned.applicableContext.fhirResources = resources;
    }
    if (tags.length) {
      cleaned.applicableContext.workflowTags = tags;
    }
  }
  return cleaned;
}

function cleanCheck(check: IRubricCheck, ordinal: number): IRubricCheck {
  const cleaned: IRubricCheck = {
    id: check.id.trim(),
    type: check.type,
    dimension: check.dimension,
    severityOverride: check.severityOverride,
    ordinal,
    enabled: check.enabled !== false,
    parameters: checkKind(check) === 'custom'
      ? cleanCustomParameters(check.parameters ?? {})
      : readOnlyReason(check) ? check.parameters ?? {} : cleanParameters(check)
  };
  return cleaned;
}

/**
 * A custom check's settings belong to its plug-in, so every key is kept: text is trimmed and fields left empty
 * are dropped, as the form leaves them. A stored check has none of either, so saving does not change it.
 */
function cleanCustomParameters(source: IRubricCheckParameters): IRubricCheckParameters {
  const cleaned: IRubricCheckParameters = {};
  Object.entries(source).forEach(([key, value]) => {
    const kept = typeof value === 'string' ? value.trim() : value;
    if (kept !== '' && kept !== null && kept !== undefined && !(typeof kept === 'number' && Number.isNaN(kept))) {
      cleaned[key] = kept;
    }
  });
  return cleaned;
}

/** A check's settings with only the keys its kind uses, trimmed, and without the ones left empty. */
function cleanParameters(check: Pick<IRubricCheck, 'type' | 'parameters'>): IRubricCheckParameters {
  const source = check.parameters ?? {};
  const cleaned: IRubricCheckParameters = {};
  const text = (key: keyof IRubricCheckParameters) => {
    const value = source[key];
    if (typeof value === 'string' && value.trim()) {
      (cleaned as Record<string, unknown>)[key as string] = value.trim();
    }
  };

  switch (checkKind(check)) {
    case 'expression':
      text('expression');
      text('failureMessage');
      text('code');
      break;
    case 'valueset':
      text('path');
      text('valueSet');
      text('system');
      // the form has no fields for these on a single value-set check, but the service accepts them, so
      // they are kept: saving must not change what is stored, nor its checksum
      text('failureMessage');
      text('code');
      break;
    case 'combined':
      cleaned.matchMode = source.matchMode === 'ALL' ? 'ALL' : 'ANY';
      text('failureMessage');
      text('code');
      cleaned.checks = (source.checks ?? []).map(child => ({
        id: child.id.trim(),
        type: child.type,
        parameters: cleanParameters(child)
      }));
      break;
    case 'conformance': {
      const profiles = trimmedList(source.profiles);
      if (profiles.length) {
        cleaned.profiles = profiles;
      }
      break;
    }
    case 'terminology':
      if (typeof source.validateCodings === 'boolean') {
        cleaned.validateCodings = source.validateCodings;
      }
      text('valueSetWhitelistRegex');
      break;
    default:
      return cleanCustomParameters(source);
  }
  return cleaned;
}

function trimmedList(values?: string[]): string[] {
  return (values ?? []).map(value => value.trim()).filter(value => value.length > 0);
}

/** Whether a scoring policy needs a roll-up; the service refuses one for a policy that does not. */
export function rollupRequired(policyType: string, settings?: IRubricSettings | null): boolean {
  const policies = settings?.scoringPolicies?.length ? settings.scoringPolicies : DEFAULT_SCORING_POLICIES;
  return policies.find(policy => policy.type === policyType)?.rollupRequired ?? true;
}

/** Whether two definitions would be stored as the same thing. */
export function sameDefinition(a: IRubricDefinition, b: IRubricDefinition): boolean {
  return JSON.stringify(cleanDefinition(a)) === JSON.stringify(cleanDefinition(b));
}

// ------------------------------------------------------------------------------------------------
// Version numbers

export type VersionPart = 'major' | 'minor' | 'patch';

function parseVersion(semver: string): [number, number, number] | null {
  const match = /^(\d+)\.(\d+)\.(\d+)$/.exec(semver.trim());
  return match ? [Number(match[1]), Number(match[2]), Number(match[3])] : null;
}

/**
 * What is wrong with a typed version number, or null when it is fine. Shared by the editor's Version field and the
 * New version popup, so both refuse the same numbers. Leading zeros are refused because the service strips them
 * (01.0.0 is saved as 1.0.0), and the user would get another number than the one typed.
 */
export function semverProblem(value: string): string | null {
  const semver = value.trim();
  const text = RUBRIC_ISSUE_TEXT;
  if (!semver) {
    return text.semverRequired;
  }
  if (!SEMVER_PATTERN.test(semver) || semver.length > MAX_SEMVER) {
    return text.semverPattern;
  }
  if (SEMVER_LEADING_ZERO.test(semver)) {
    return text.semverLeadingZeros(semver.split('.').map(part => part.replace(/^0+(?=\d)/, '')).join('.'));
  }
  if (compareVersions(semver, '0.0.0') === 0) {
    return text.semverReserved;
  }
  return null;
}

/** Negative when a is the older version, positive when it is the newer, zero when they are the same. */
export function compareVersions(a: string, b: string): number {
  const left = parseVersion(a);
  const right = parseVersion(b);
  if (!left || !right) {
    return a.localeCompare(b);
  }
  return left[0] - right[0] || left[1] - right[1] || left[2] - right[2];
}

/** The version after this one, stepping the part asked for and zeroing the parts below it. */
export function bumpVersion(semver: string, part: VersionPart): string {
  const [major, minor, patch] = parseVersion(semver) ?? [0, 0, 0];
  switch (part) {
    case 'major':
      return `${major + 1}.0.0`;
    case 'minor':
      return `${major}.${minor + 1}.0`;
    default:
      return `${major}.${minor}.${patch + 1}`;
  }
}

/**
 * The next version to offer for a rubric: a step above its newest version, whatever that version's state.
 * A step above the version being copied could land on one that already exists.
 */
export function nextVersion(existing: string[], part: VersionPart = 'patch'): string {
  const valid = existing.filter(semver => parseVersion(semver) !== null);
  if (valid.length === 0) {
    return FIRST_SEMVER;
  }
  const newest = valid.reduce((a, b) => compareVersions(a, b) >= 0 ? a : b);
  return bumpVersion(newest, part);
}

// ------------------------------------------------------------------------------------------------
// Problems

/** Something wrong with a definition, and where in the form it belongs. */
export interface RubricIssue {
  /** Where the problem is, in the service's own words: `semver`, `checks[c1].parameters.expression`. */
  path: string;
  message: string;
  /** The form field it belongs to; empty when it belongs to the whole section. */
  field: string;
  /** The check it is about, by position; absent when it is about the rubric itself. */
  checkIndex?: number;
}

function issue(path: string, message: string, field: string, checkIndex?: number): RubricIssue {
  return checkIndex === undefined ? { path, message, field } : { path, message, field, checkIndex };
}

/**
 * Everything to fix: the service's findings, then the client's for any field the service did not already report
 * on (the two often word the same problem differently).
 */
export function mergeIssues(server: RubricIssue[], client: RubricIssue[]): RubricIssue[] {
  if (!server.length) {
    return client;
  }
  const key = (issue: RubricIssue) => `${issue.checkIndex ?? ''}|${issue.field}`;
  const covered = new Set(server.filter(issue => issue.field).map(key));
  return [...server, ...client.filter(issue => !covered.has(key(issue)))];
}

/** Problems for one field of the rubric, or of one check. */
export function issuesFor(issues: RubricIssue[], field: string, checkIndex?: number): RubricIssue[] {
  return issues.filter(candidate => candidate.field === field && candidate.checkIndex === checkIndex);
}

/** Every problem with one check, whichever field it is on. */
export function issuesForCheck(issues: RubricIssue[], checkIndex: number): RubricIssue[] {
  return issues.filter(candidate => candidate.checkIndex === checkIndex);
}

/**
 * The words of the problems found while typing, as the V8 mockup puts them: short, said on the field, and
 * specific about what to change ("Can't start or end with a dot or hyphen" rather than the whole rule).
 * Kept together so the wording stays consistent; the service's own problems keep the service's words.
 */
export const RUBRIC_ISSUE_TEXT = {
  idRequired: 'Rubric id is required',
  idLength: (min: number, max: number) => `Must be ${min} to ${max} characters`,
  idCharacters: 'Only lowercase letters, numbers, dots and hyphens',
  idEnds: "Can't start or end with a dot or hyphen",
  idDoubleSeparator: 'Use one dot or hyphen between words',
  idPattern: 'Use lowercase letters and numbers, separated by . or -',
  semverRequired: 'Version is required',
  semverPattern: 'Use three numbers with dots, like 1.0.0',
  semverLeadingZeros: (clean: string) => `Remove the leading zeros: ${clean}`,
  semverReserved: '0.0.0 is reserved',
  tooLong: (max: number) => `Must be ${max} characters or fewer`,
  dimensionsRequired: 'Select at least one dimension',
  scoringRequired: 'Pick how this rubric is scored',
  rollupRequired: 'Pick how results are combined',
  notAResource: (value: string) => `"${value}" isn't a FHIR R4 resource type`,
  tooManyResources: (max: number) => `At most ${max} resource types`,
  tooManyTags: (max: number) => `At most ${max} tags`,
  alreadyAdded: (value: string) => `"${value}" is already added`,
  tagTooLong: (value: string, max: number) => `"${value.slice(0, 20)}…" is longer than ${max} characters`,
  checksRequired: 'Add at least one check',
  tooManyChecks: (max: number) => `At most ${max} checks per version`,
  noneTurnedOn: 'Turn on at least one check',
  checkIdTaken: (id: string, position: number) => `Check id must be different. "${id}" is already used by check #${position}`,
  checkIdRequired: 'Check id is required',
  severityRequired: 'Pick a severity',
  dimensionRequired: 'Pick a dimension',
  dimensionPinned: (type: string, dimension: string) => `${type} checks always score ${dimension}`,
  dimensionNotScored: (dimension: string) => `${dimension} isn't one of this checklist's dimensions`,
  settingNotAllowed: (name: string) => `Setting "${name}" isn't allowed for this check type`,
  codeTooLong: (max: number) => `Code must be ${max} characters or fewer`,
  expressionRequired: 'A FHIRPath expression is required',
  expressionUnbalanced: 'Expression has unbalanced brackets or quotes',
  pathRequired: 'Field to check (path) is required',
  valueSetRequired: 'Value set URL is required',
  valueSetUrl: 'Value set must be a full URL (optional |version)',
  systemUrl: 'Code system must be a full URL (optional |version)',
  conditionsRequired: 'Add at least one condition to combine',
  tooManyConditions: (max: number) => `At most ${max} conditions per group`,
  tooDeep: (max: number) => `Groups can be nested at most ${max} levels deep`,
  matchMode: (modes: string[]) => `Match mode must be ${modes.join(' or ')}`,
  condition: (position: number, id: string) => `Condition ${position}${id ? ` (${id})` : ''}`,
  conditionIdRequired: 'id is required',
  conditionIdTooLong: 'id is too long',
  conditionIdTaken: 'id is already used in this group',
  tooManyProfiles: (max: number) => `At most ${max} profiles`,
  profilesUnique: 'Profiles must be unique',
  profileUrl: (url: string) => `Profile "${url}" must be a full URL (optional |version)`,
  patternTooLong: (max: number) => `Pattern must be ${max} characters or fewer`,
  patternInvalid: "Value-set pattern isn't a valid regular expression",

  // Custom checks
  pluginRequired: 'Plug-in id is required',
  pluginTooLong: (max: number) => `Plug-in id must be ${max} characters or fewer`,
  notANumber: 'Must be a number',
  rangeReversed: "Maximum can't be less than minimum"
};

const MIN_ID = 3;
const DEFAULT_MATCH_MODES = ['ANY', 'ALL'];
const DEFAULT_MAX_DEPTH = 5;

/** What is wrong with an id that does not fit the pattern, as specifically as can be said. */
function idProblem(id: string): string {
  const text = RUBRIC_ISSUE_TEXT;
  if (/[^a-z0-9.-]/.test(id)) {
    return text.idCharacters;
  }
  if (/^[.-]|[.-]$/.test(id)) {
    return text.idEnds;
  }
  if (/[.-]{2}/.test(id)) {
    return text.idDoubleSeparator;
  }
  return text.idPattern;
}

/** Brackets and quotes that are not closed: the one FHIRPath mistake that can be seen without parsing it. */
export function unbalancedExpression(expression: string): boolean {
  const closing: Record<string, string> = { '(': ')', '[': ']', '{': '}' };
  const open: string[] = [];
  let quote: string | null = null;
  for (let i = 0; i < expression.length; i++) {
    const ch = expression[i];
    if (quote) {
      if (ch === '\\') {
        i++; // an escaped character, such as \' inside a string
      } else if (ch === quote) {
        quote = null;
      }
    } else if (ch === "'" || ch === '"' || ch === '`') {
      quote = ch;
    } else if (closing[ch]) {
      open.push(closing[ch]);
    } else if (ch === ')' || ch === ']' || ch === '}') {
      if (open.pop() !== ch) {
        return true;
      }
    }
  }
  return quote !== null || open.length > 0;
}

/** A check type or dimension in the service's words, or in plain case when its settings are missing. */
function typeName(type: string, settings: IRubricSettings | null | undefined): string {
  return settings?.checkTypes?.find(candidate => candidate.type === type)?.label || plainCase(type);
}

function dimensionLabel(dimension: string, settings: IRubricSettings | null | undefined): string {
  return settings?.dimensionDetails?.find(candidate => candidate.code === dimension)?.label || plainCase(dimension);
}

function plainCase(code: string): string {
  const words = code.replace(/_/g, ' ').toLowerCase();
  return words.charAt(0).toUpperCase() + words.slice(1);
}

/**
 * What the service would refuse about a definition, as far as that can be told without asking it. It
 * cannot tell whether a FHIRPath expression parses, for one; Validate asks the service for the rest.
 */
/** How a form calls findIssues. `customChecks`: the form can edit custom checks, so their problems are its to show. */
export interface IssueOptions {
  customChecks?: boolean;
}

export function findIssues(definition: IRubricDefinition, settings?: IRubricSettings | null, options: IssueOptions = {}): RubricIssue[] {
  const issues: RubricIssue[] = [];
  const limits = { ...DEFAULT_LIMITS, ...(settings ?? {}) };
  const text = RUBRIC_ISSUE_TEXT;
  const minId = settings?.idMinLength || MIN_ID;
  const maxId = settings?.idMaxLength || MAX_ID;

  const id = definition.id.trim();
  if (!id) {
    issues.push(issue('id', text.idRequired, 'id'));
  } else if (id.length < minId || id.length > maxId) {
    issues.push(issue('id', text.idLength(minId, maxId), 'id'));
  } else if (!RUBRIC_ID_PATTERN.test(id)) {
    issues.push(issue('id', idProblem(id), 'id'));
  }

  const semverIssue = semverProblem(definition.semver);
  if (semverIssue) {
    issues.push(issue('semver', semverIssue, 'semver'));
  }

  const maxTitle = settings?.titleMaxLength || MAX_TITLE;
  const maxOwner = settings?.ownerMaxLength || MAX_OWNER;
  if ((definition.title?.trim().length ?? 0) > maxTitle) {
    issues.push(issue('title', text.tooLong(maxTitle), 'title'));
  }
  if ((definition.owner?.trim().length ?? 0) > maxOwner) {
    issues.push(issue('owner', text.tooLong(maxOwner), 'owner'));
  }

  if (definition.dimensions.length === 0) {
    issues.push(issue('dimensions', text.dimensionsRequired, 'dimensions'));
  }

  if (!definition.scoringPolicy?.type) {
    issues.push(issue('scoringPolicy.type', text.scoringRequired, 'scoringPolicy.type'));
  } else if (rollupRequired(definition.scoringPolicy.type, settings) && !definition.scoringPolicy.rollup) {
    issues.push(issue('scoringPolicy.rollup', text.rollupRequired, 'scoringPolicy.rollup'));
  }

  findListIssues(issues, 'applicableContext.fhirResources', definition.applicableContext?.fhirResources,
    limits.maxApplicableContextEntries, text.tooManyResources,
    value => settings?.fhirResourceTypes?.length && !settings.fhirResourceTypes.includes(value) ? text.notAResource(value) : null);
  findListIssues(issues, 'applicableContext.workflowTags', definition.applicableContext?.workflowTags,
    limits.maxApplicableContextEntries, text.tooManyTags,
    value => value.length > MAX_WORKFLOW_TAG ? text.tagTooLong(value, MAX_WORKFLOW_TAG) : null);

  if (definition.checks.length === 0) {
    issues.push(issue('checks', text.checksRequired, 'checks'));
  } else {
    if (definition.checks.length > limits.maxChecks) {
      issues.push(issue('checks', text.tooManyChecks(limits.maxChecks), 'checks'));
    }
    if (definition.checks.every(check => check.enabled === false)) {
      issues.push(issue('checks', text.noneTurnedOn, 'checks'));
    }
  }

  const seenIds = new Map<string, number>();
  definition.checks.forEach((check, index) => {
    findCheckIssues(issues, check, index, definition, settings, limits, !!options.customChecks);
    const checkId = check.id.trim();
    if (checkId) {
      const first = seenIds.get(checkId);
      if (first !== undefined) {
        issues.push(issue(`checks[${checkId}]`, text.checkIdTaken(checkId, first + 1), 'id', index));
      } else {
        seenIds.set(checkId, index);
      }
    }
  });

  return issues;
}

function findListIssues(
  issues: RubricIssue[], path: string, values: string[] | undefined, max: number, tooMany: (max: number) => string,
  each: (value: string) => string | null | undefined | false | 0 | ''): void {
  const list = trimmedList(values);
  if (list.length > max) {
    issues.push(issue(path, tooMany(max), path));
  }
  const seen = new Set<string>();
  for (const value of list) {
    if (seen.has(value)) {
      issues.push(issue(path, RUBRIC_ISSUE_TEXT.alreadyAdded(value), path));
    }
    seen.add(value);
    const problem = each(value);
    if (problem) {
      issues.push(issue(path, problem, path));
    }
  }
}

type IssueLimits = typeof DEFAULT_LIMITS & { maxCombinatorDepth?: number };

function findCheckIssues(
  issues: RubricIssue[], check: IRubricCheck, index: number, definition: IRubricDefinition,
  settings: IRubricSettings | null | undefined, limits: IssueLimits, customEditable: boolean): void {
  // A check the form cannot edit is the service's to judge: it cannot be put right here.
  if (readOnlyReason(check, customEditable)) {
    return;
  }
  const text = RUBRIC_ISSUE_TEXT;
  const label = check.id.trim() || `#${index + 1}`;
  const at = (suffix: string) => `checks[${label}]${suffix}`;
  const add = (field: string, message: string) => issues.push(issue(at(field ? `.${field}` : ''), message, field, index));

  // a check id follows the rubric id's rules (agreed 28 Dec), though the service only limits its length
  const checkId = check.id.trim();
  const minId = settings?.idMinLength || MIN_ID;
  const maxId = settings?.idMaxLength || MAX_ID;
  if (!checkId) {
    add('id', text.checkIdRequired);
  } else if (checkId.length < minId || checkId.length > maxId) {
    add('id', text.idLength(minId, maxId));
  } else if (!RUBRIC_ID_PATTERN.test(checkId)) {
    add('id', idProblem(checkId));
  }
  if (!check.severityOverride) {
    add('severityOverride', text.severityRequired);
  }
  if (!check.dimension) {
    add('dimension', text.dimensionRequired);
  } else {
    const required = requiredDimension(check.type, settings);
    if (required && check.dimension !== required) {
      add('dimension', text.dimensionPinned(typeName(check.type, settings), dimensionLabel(required, settings)));
    } else if (!definition.dimensions.includes(check.dimension)) {
      add('dimension', text.dimensionNotScored(dimensionLabel(check.dimension, settings)));
    }
  }

  findParameterIssues(check, settings, limits, add, '', 1);
}

function findParameterIssues(
  check: Pick<IRubricCheck, 'type' | 'parameters'>, settings: IRubricSettings | null | undefined, limits: IssueLimits,
  add: (field: string, message: string) => void, prefix: string, depth: number): void {
  const issueText = RUBRIC_ISSUE_TEXT;
  const parameters = check.parameters ?? {};
  const field = (name: string) => `${prefix}parameters.${name}`;
  const text = (name: keyof IRubricCheckParameters) => {
    const value = parameters[name];
    return typeof value === 'string' ? value.trim() : '';
  };
  const code = () => {
    if (text('code').length > MAX_CODE) {
      add(field('code'), issueText.codeTooLong(MAX_CODE));
    }
  };

  // only settings the service names for this type; empty ones are dropped on save, so they do not count
  const allowed = settings?.checkTypes?.find(candidate => candidate.type === check.type)?.parameters;
  if (allowed?.length) {
    Object.entries(parameters)
      .filter(([name, value]) => !allowed.includes(name) && value !== '' && value !== null && value !== undefined
        && !(Array.isArray(value) && value.length === 0))
      .forEach(([name]) => add(prefix ? `${prefix}type` : '', issueText.settingNotAllowed(name)));
  }

  switch (checkKind(check)) {
    case 'expression':
      if (!text('expression')) {
        add(field('expression'), issueText.expressionRequired);
      } else if (unbalancedExpression(text('expression'))) {
        add(field('expression'), issueText.expressionUnbalanced);
      }
      code();
      break;

    case 'valueset':
      if (!text('path')) {
        add(field('path'), issueText.pathRequired);
      }
      if (!text('valueSet')) {
        add(field('valueSet'), issueText.valueSetRequired);
      } else if (!CANONICAL_PATTERN.test(text('valueSet'))) {
        add(field('valueSet'), issueText.valueSetUrl);
      }
      if (text('system') && !CANONICAL_PATTERN.test(text('system'))) {
        add(field('system'), issueText.systemUrl);
      }
      break;

    case 'combined': {
      const children = parameters.checks ?? [];
      const maxDepth = limits.maxCombinatorDepth || DEFAULT_MAX_DEPTH;
      if (children.length === 0) {
        add(field('checks'), issueText.conditionsRequired);
      } else if (children.length > limits.maxCombinatorChecks) {
        add(field('checks'), issueText.tooManyConditions(limits.maxCombinatorChecks));
      }
      if (depth > maxDepth) {
        add(field('checks'), issueText.tooDeep(maxDepth));
      }
      const modes = settings?.matchModes?.length ? settings.matchModes : DEFAULT_MATCH_MODES;
      if (text('matchMode') && !modes.includes(text('matchMode'))) {
        add(field('matchMode'), issueText.matchMode(modes));
      }
      code();
      const seen = new Set<string>();
      children.forEach((child, childIndex) => {
        const childPrefix = `${prefix}parameters.checks[${childIndex}].`;
        const childId = child.id.trim();
        // the mockup names the condition, so the problem is clear in the issues card as well as on the field
        const named = `${issueText.condition(childIndex + 1, childId)}: `;
        const addToChild = (childField: string, message: string) => add(childField, named + message);
        if (!childId) {
          add(`${childPrefix}id`, named + issueText.conditionIdRequired);
        } else if (childId.length > MAX_ID) {
          add(`${childPrefix}id`, named + issueText.conditionIdTooLong);
        } else if (seen.has(childId)) {
          add(`${childPrefix}id`, named + issueText.conditionIdTaken);
        }
        seen.add(childId);
        findParameterIssues(child, settings, limits, addToChild, childPrefix, depth + 1);
      });
      break;
    }

    case 'conformance': {
      const profiles = trimmedList(parameters.profiles);
      if (profiles.length > limits.maxProfiles) {
        add(field('profiles'), issueText.tooManyProfiles(limits.maxProfiles));
      }
      if (new Set(profiles).size !== profiles.length) {
        add(field('profiles'), issueText.profilesUnique);
      }
      profiles.filter(profile => !CANONICAL_PATTERN.test(profile))
        .forEach(profile => add(field('profiles'), issueText.profileUrl(profile)));
      break;
    }

    case 'terminology': {
      const pattern = text('valueSetWhitelistRegex');
      if (pattern.length > MAX_REGEX) {
        add(field('valueSetWhitelistRegex'), issueText.patternTooLong(MAX_REGEX));
      } else if (pattern) {
        try {
          new RegExp(pattern);
        } catch {
          add(field('valueSetWhitelistRegex'), issueText.patternInvalid);
        }
      }
      break;
    }

    case 'custom': {
      // the service runs a plug-in by its id only (a class name is never loaded), so the id is what it needs
      if (!text('customCheckId')) {
        add(field('customCheckId'), issueText.pluginRequired);
      } else if (text('customCheckId').length > MAX_CODE) {
        add(field('customCheckId'), issueText.pluginTooLong(MAX_CODE));
      }
      const bound = (name: 'min' | 'max') => {
        const value = parameters[name];
        if (value === undefined || value === null || (value as unknown) === '') {
          return null;
        }
        if (typeof value !== 'number' || !Number.isFinite(value)) {
          add(field(name), issueText.notANumber);
          return null;
        }
        return value;
      };
      const min = bound('min');
      const max = bound('max');
      if (min !== null && max !== null && min > max) {
        add(field('max'), issueText.rangeReversed);
      }
      if (text('path') && unbalancedExpression(text('path'))) {
        add(field('path'), issueText.expressionUnbalanced);
      }
      code();
      break;
    }
  }
}

// ------------------------------------------------------------------------------------------------
// The service's own problems

const DETAIL_FIELDS = ['id', 'semver', 'title', 'owner', 'dimensions'];
/** The code some of the service's errors start with, such as `NUMERIC_FIELD_NOT_ALLOWED: `. */
export const SERVICE_ERROR_CODE = /^[A-Z][A-Z0-9_]+: /;

/**
 * Places one of the service's errors on the form. The service words each as `<where>: <what>`, with a
 * check named by its id (`checks[c1]`), by its position when it has none (`checks[0]`), or, for a child
 * of a combined check, by `parent.child`. An error that names no place the form knows is kept whole,
 * for the summary. Some start with a code (`NUMERIC_VALUE_INVALID: scoringPolicy.thresholds: ...`), which is
 * dropped: the message says the same in words.
 */
export function placeServerError(serverError: string, definition: IRubricDefinition): RubricIssue {
  const error = serverError.replace(SERVICE_ERROR_CODE, '');
  const separator = error.indexOf(': ');
  const path = separator > 0 ? error.slice(0, separator) : '';
  const message = separator > 0 ? error.slice(separator + 2) : error;

  const check = /^checks\[([^\]]*)\](.*)$/.exec(path);
  if (!check) {
    if (DETAIL_FIELDS.includes(path) || path === 'checks'
      || path.startsWith('scoringPolicy') || path.startsWith('applicableContext')) {
      // `applicableContext.fhirResources[0]` belongs to the list it is an entry of.
      return issue(path, message, path.replace(/\[\d+\]$/, '').replace(/^scoringPolicy$/, 'scoringPolicy.type'));
    }
    return issue(path, message, '');
  }

  const [, label, rest] = check;
  const checkIndex = findCheck(definition, label);
  if (checkIndex === undefined) {
    return issue(path, message, '');
  }
  return issue(path, message, serverCheckField(rest, message), checkIndex);
}

function findCheck(definition: IRubricDefinition, label: string): number | undefined {
  const byId = definition.checks.findIndex(check => check.id === label);
  if (byId >= 0) {
    return byId;
  }
  // A child of a combined check is named parent.child; it belongs with its parent.
  const byParent = definition.checks.findIndex(check => check.id && label.startsWith(`${check.id}.`));
  if (byParent >= 0) {
    return byParent;
  }
  if (/^\d+$/.test(label)) {
    const position = Number(label);
    return position < definition.checks.length ? position : undefined;
  }
  return undefined;
}

/** The field of a check an error is about: named after the `]`, or in the message when it is not. */
function serverCheckField(rest: string, message: string): string {
  const named = rest.replace(/^\./, '').replace(/\[\d+\]$/, '');
  if (named && named !== 'parameters') {
    return named;
  }
  const required = /requires parameters\.(\w+)/.exec(message);
  if (required) {
    return `parameters.${required[1]}`;
  }
  if (/FHIRPath expression/i.test(message)) {
    return 'parameters.expression';
  }
  const leading = /^(id|type|dimension|severityOverride|ordinal)\b/.exec(message);
  if (leading) {
    return leading[1];
  }
  if (/duplicate check id/.test(message)) {
    return 'id';
  }
  return '';
}
