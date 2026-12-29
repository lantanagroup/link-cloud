import {
  IRubricCheck,
  IRubricDefinition,
  IRubricScoringPolicy,
  IRubricSettings,
  IRubricVersionSummary,
  RubricCheckType,
  RubricDimension,
  RubricLifecycleAction,
  RubricResultStatus,
  RubricSeverity,
  RubricVersionStatus
} from '../../interfaces/validation/rubric.interface';
import { RUBRIC_V2_TEXT } from './rubric-v2-shared/rubric-v2-text.constants';

// How the rubric screens word what the Validation service returns. The words live in the V2 text constants, so
// the list, the rubric page and the version page say the same thing for the same value.
const LABELS = RUBRIC_V2_TEXT.labels;
const STATUS_LABELS = LABELS.status;
const DIMENSION_LABELS = LABELS.dimension;
const CHECK_TYPE_LABELS = LABELS.checkType;
const SEVERITY_LABELS = LABELS.severity;
const RESULT_LABELS = LABELS.result;
const ACTION_LABELS = LABELS.action;
const SCORING_LABELS = LABELS.scoring;
const ROLLUP_LABELS = LABELS.rollup;

/** A value the screens have no wording for is shown as it came, so a new one is visible, not blank. */
function label<T extends string>(labels: Record<T, string>, value: T | null | undefined): string {
  return value ? labels[value] ?? value : '';
}

export const statusLabel = (status?: RubricVersionStatus | null): string => label(STATUS_LABELS, status);
export const dimensionLabel = (dimension?: RubricDimension | null): string => label(DIMENSION_LABELS, dimension);
export const checkTypeLabel = (type?: RubricCheckType | null): string => label(CHECK_TYPE_LABELS, type);
export const severityLabel = (severity?: RubricSeverity | null): string => label(SEVERITY_LABELS, severity);
export const resultLabel = (result?: RubricResultStatus | null): string => label(RESULT_LABELS, result);
export const actionLabel = (action?: RubricLifecycleAction | null): string => label(ACTION_LABELS, action);
export const scoringTypeLabel = (type?: string | null): string => label(SCORING_LABELS, type);
export const rollupLabel = (rollup?: string | null): string => label(ROLLUP_LABELS, rollup);

/** "Dimension status, worst of", or just the policy when it has no roll-up. */
export function scoringLabel(policy?: IRubricScoringPolicy | null): string {
  if (!policy?.type) {
    return '';
  }
  const type = SCORING_LABELS[policy.type] ?? policy.type;
  if (!policy.rollup) {
    return type;
  }
  return `${type}, ${(ROLLUP_LABELS[policy.rollup] ?? policy.rollup).toLowerCase()}`;
}

/** How the reporting pipeline uses a rubric: its result decides validation, or it is only compared. */
export type RubricPipelineUse = 'decides' | 'compared';

/**
 * Whether the reporting pipeline is using this rubric, and how. A rubric is in use when it is the one the
 * pipeline is set to evaluate against and the rubric engine runs there at all: either deciding whether a
 * patient passes, or running beside the validator that decides so the two can be compared. Named in the
 * settings but with the engine off both ways, it never runs, so it is not in use.
 */
export function pipelineUse(settings: IRubricSettings | null | undefined, rubricId: string): RubricPipelineUse | null {
  if (!settings?.pipelineRubricId || settings.pipelineRubricId !== rubricId) {
    return null;
  }
  if (settings.pipelineEnabled) {
    return 'decides';
  }
  return settings.pipelineShadowEnabled ? 'compared' : null;
}

/** What "In Use" means for this rubric, for a tooltip. */
export function pipelineUseTitle(use: RubricPipelineUse | null): string {
  switch (use) {
    case 'decides':
      return LABELS.pipelineDecides;
    case 'compared':
      return LABELS.pipelineCompared;
    default:
      return '';
  }
}

/** The newest version in a status. The service returns a rubric's versions newest first. */
export function newestInStatus(
  versions: IRubricVersionSummary[] | undefined, status: RubricVersionStatus): IRubricVersionSummary | undefined {
  return versions?.find(version => version.status === status);
}

/** "Not run", or the outcome of the last dry run against the version's current definition. */
export function dryRunLabel(version: Pick<IRubricVersionSummary, 'dryRunCompletedAt' | 'dryRunStatus'>): string {
  if (!version.dryRunCompletedAt) {
    return LABELS.notRun;
  }
  return resultLabel(version.dryRunStatus) || LABELS.completed;
}

/** A check is enabled unless it says otherwise. */
export const isCheckEnabled = (check: IRubricCheck): boolean => check.enabled !== false;

/** A combined value-set check: one that passes or fails on its child checks. */
export const isCombinedCheck = (check: IRubricCheck): boolean => Array.isArray(check.parameters?.checks);

/** One line saying what a check tests, for a table row. */
export function checkSummary(check: IRubricCheck): string {
  const parameters = check.parameters ?? {};

  if (isCombinedCheck(check)) {
    const children = parameters.checks ?? [];
    return LABELS.combinedSummary(parameters.matchMode === 'ALL', children.length);
  }

  switch (check.type) {
    case 'FHIR_CONFORMANCE':
      return parameters.profiles?.length
        ? parameters.profiles.join(', ')
        : LABELS.ownProfile;
    case 'VALUESET':
      return [parameters.path, parameters.valueSet].filter(Boolean).join(LABELS.valueSetIn);
    case 'TERMINOLOGY':
      return parameters.valueSetWhitelistRegex
        ? LABELS.valueSetsMatching(parameters.valueSetWhitelistRegex)
        : LABELS.terminologyAny;
    case 'CUSTOM':
      return String(parameters['customCheckId'] ?? parameters['className'] ?? '');
    default:
      return parameters.expression ?? '';
  }
}

/**
 * The checks in the order they run: by ordinal, otherwise as written. Those without an ordinal come first,
 * because the service runs them in its database's ascending order and SQL Server sorts NULL first.
 */
export function orderedChecks(definition?: IRubricDefinition | null): IRubricCheck[] {
  const checks = definition?.checks ?? [];
  return checks
    .map((check, index) => ({ check, index }))
    .sort((a, b) => (a.check.ordinal ?? -1) - (b.check.ordinal ?? -1) || a.index - b.index)
    .map(entry => entry.check);
}

/** A setting of a check, worded for a reader. */
export interface CheckSetting {
  key: string;
  label: string;
  value: string;
}

const SETTING_LABELS = LABELS.setting;

/** The name of a check's setting; one the screens have no wording for is shown as it is written. */
export const settingLabel = (key: string): string => SETTING_LABELS[key] ?? key;

/** A setting's value as text. */
export function settingValue(key: string, value: unknown): string {
  if (key === 'matchMode') {
    return value === 'ALL' ? LABELS.matchAll : LABELS.matchAny;
  }
  if (typeof value === 'boolean') {
    return value ? LABELS.yes : LABELS.no;
  }
  if (Array.isArray(value)) {
    return value.join('\n');
  }
  return typeof value === 'object' ? JSON.stringify(value) : String(value);
}

/** A check's settings as label and value, in the order they were written. Child checks are not among them. */
export function checkSettings(check: IRubricCheck): CheckSetting[] {
  return Object.entries(check.parameters ?? {})
    .filter(([key, value]) => key !== 'checks' && value !== null && value !== undefined && value !== '')
    .map(([key, value]) => ({ key, label: settingLabel(key), value: settingValue(key, value) }));
}
