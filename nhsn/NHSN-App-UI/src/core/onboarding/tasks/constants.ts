export const AUTOSAVE_DEBOUNCE_MS = 1500;

export const AUTOSAVE_MAX_WAIT_MS = 10_000;

export const AUTOSAVE_RETRY_DELAYS_MS = [2000, 4000, 8000, 16_000, 30_000] as const;

export const AUTOSAVE_BACKUP_KEY_PREFIX = 'nhsn-autosave:';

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
