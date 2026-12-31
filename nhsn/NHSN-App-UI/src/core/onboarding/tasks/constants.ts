import type {TaskDisplayStatus} from '../../api/contracts';
import type {IconName} from '../../fields';
import {TASK_STATUS, type TaskStatus, ICON_NAME} from '../../shared/appConstants';

export const AUTOSAVE_DEBOUNCE_MS = 1500;

export const AUTOSAVE_MAX_WAIT_MS = 10_000;

export const AUTOSAVE_RETRY_DELAYS_MS = [2000, 4000, 8000, 16_000, 30_000] as const;

export const AUTOSAVE_BACKUP_KEY_PREFIX = 'nhsn-autosave:';

export const SHOWN_ERRORS_KEY_PREFIX = 'nhsn-shown-errors:';

export const AUTOSAVE_STATUS = {
  saved: 'saved',
  pending: 'pending',
  saving: 'saving',
  invalid: 'invalid',
  retrying: 'retrying',
  conflict: 'conflict',
  blocked: 'blocked'
} as const;

export type AutosaveStatusKind = (typeof AUTOSAVE_STATUS)[keyof typeof AUTOSAVE_STATUS];

export const AUTOSAVE_STATUS_LABEL_KEYS: Record<AutosaveStatusKind, string> = {
  saved: 'onboarding:tasks.autosave.saved',
  pending: 'onboarding:tasks.autosave.pending',
  saving: 'onboarding:tasks.autosave.saving',
  invalid: 'onboarding:tasks.autosave.invalid',
  retrying: 'onboarding:tasks.autosave.retrying',
  conflict: 'onboarding:tasks.autosave.conflict',
  blocked: 'onboarding:tasks.autosave.blocked'
};

/** Translation key for an error code (onboarding:tasks.errors.<code>), the BFF's or the UI's own `required`. */
export function taskErrorKey(code: string): string {
  return `onboarding:tasks.errors.${code}`;
}

const UNSAVED_STATUSES: ReadonlySet<AutosaveStatusKind> = new Set([
  AUTOSAVE_STATUS.pending,
  AUTOSAVE_STATUS.saving,
  AUTOSAVE_STATUS.invalid,
  AUTOSAVE_STATUS.retrying
]);

export function isUnsaved(kind: AutosaveStatusKind): boolean {
  return UNSAVED_STATUSES.has(kind);
}

/** A conflict or refusal: nothing on the screen can be saved any more. */
export function isStuck(kind: AutosaveStatusKind): boolean {
  return kind === AUTOSAVE_STATUS.conflict || kind === AUTOSAVE_STATUS.blocked;
}

export const TASK_STUCK_SELECTOR = '[data-task-stuck]';

export const TASK_STATUS_CHIP: Record<TaskDisplayStatus, {status: TaskStatus; labelKey: string}> = {
  NotAvailable: {status: TASK_STATUS.LOCKED, labelKey: 'onboarding:dashboard.status.locked'},
  Ready: {status: TASK_STATUS.NONE, labelKey: 'onboarding:tasks.status.notStarted'},
  InProgress: {status: TASK_STATUS.PROGRESS, labelKey: 'onboarding:dashboard.status.progress'},
  Recheck: {status: TASK_STATUS.ATTENTION, labelKey: 'onboarding:dashboard.status.attention'},
  NeedsAttention: {status: TASK_STATUS.ATTENTION, labelKey: 'onboarding:dashboard.status.attention'},
  Complete: {status: TASK_STATUS.DONE, labelKey: 'onboarding:dashboard.status.complete'}
};

export const EXPERT_ICON_SIZE = 18;

/** `key` names the copy under `tasks.experts`. */
export const EXPERT_ROLES: ReadonlyArray<{key: string; icon: IconName}> = [
  {key: 'it', icon: ICON_NAME.EXPERT_IT_EHR},
  {key: 'mapping', icon: ICON_NAME.EXPERT_MAPPING},
  {key: 'clinical', icon: ICON_NAME.EXPERT_QUALITY}
];

export const OID_URN = /^urn:oid:[0-2](\.(0|[1-9]\d*))+$/;
export const UUID_URN = /^urn:uuid:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
