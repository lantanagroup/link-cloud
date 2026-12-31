import {useEffect, useRef, useState} from 'react';
import {useApiClient} from '../../api/ApiClientContext';
import {HttpError, isPreconditionFailed, isRefused, isValidationFailed, isWriteLocked, type FieldErrors} from '../../api/http';
import type {AutoSavedTaskKey, OnboardingTaskState, TaskSaved, TaskValuesByKey} from '../../api/contracts';
import {useStableCallback} from '../StepChrome';
import {
  AUTOSAVE_BACKUP_KEY_PREFIX,
  AUTOSAVE_DEBOUNCE_MS,
  AUTOSAVE_MAX_WAIT_MS,
  AUTOSAVE_RETRY_DELAYS_MS,
  AUTOSAVE_STATUS
} from './constants';

export type AutosaveStatus =
  | {kind: typeof AUTOSAVE_STATUS.saved}
  | {kind: typeof AUTOSAVE_STATUS.pending}
  | {kind: typeof AUTOSAVE_STATUS.saving}
  | {kind: typeof AUTOSAVE_STATUS.invalid; errors: FieldErrors}
  | {kind: typeof AUTOSAVE_STATUS.retrying}
  | {kind: typeof AUTOSAVE_STATUS.conflict}
  | {kind: typeof AUTOSAVE_STATUS.blocked; errorCode?: string};

export interface TaskAutosaveOptions<K extends AutoSavedTaskKey> {
  facilityId: string;
  task: K;
  /** The form's current values. On the first render, taken as what the BFF already holds. */
  values: TaskValuesByKey[K];
  /** From the task's GET; null before its first save. */
  rowVersion: string | null;
  /** From the task's GET. A screen that runs evidence actions passes it, so one that ends unseen isn't taken for a conflict. */
  dataHash?: string | null;
  /** Every save returns every task's status; the dashboard, sub-nav and help drawer read it. */
  onSaved: (tasks: OnboardingTaskState[]) => void;
  /** Keep unsaved values in sessionStorage across a reload. Pass false for values that can carry patient identifiers. */
  backup?: boolean;
  /** False while the values have a format error: nothing is sent, and leave() refuses. */
  canSave?: boolean;
  /** The BFF refused the values with field errors (422). */
  onRejected?: (errors: FieldErrors) => void;
}

export interface TaskAutosave<K extends AutoSavedTaskKey> {
  status: AutosaveStatus;
  /** Values an earlier session didn't get saved, still based on the current RowVersion; apply them to the form. */
  restored: TaskValuesByKey[K] | null;
  /** An earlier session's unsaved values were dropped because the task has changed since. */
  backupDiscarded: boolean;
  /** Sends pending edits now. `force` sends even unchanged values, so the BFF re-checks evidence. */
  saveNow: (options?: {force?: boolean}) => Promise<void>;
  /**
   * Runs Test Connection, a census pull or a census review: sends pending edits first, runs the
   * action against the saved values, adopts the RowVersion it returns, then forces the save that
   * notices the new evidence. Resolves null, without running the action, while edits can't be saved.
   */
  runEvidenceAction: <R extends TaskSaved>(action: (rowVersion: string | null) => Promise<R>) => Promise<R | null>;
  /** Leaving the task: sends what is pending and waits. False means stay; `status` says why. */
  leave: () => Promise<boolean>;
  /** Drops unsaved edits so nothing sends them, and returns the values the BFF last accepted. */
  discard: () => TaskValuesByKey[K];
  savedValues: () => TaskValuesByKey[K];
}

interface StoredBackup {
  values: unknown;
  baseRowVersion: string | null;
}

/**
 * Debounced auto-save for one task page. Every save is the full task save on the BFF, which
 * validates, stores a draft or writes complete values to Link, and resets dependents; there is no
 * separate save on leaving. Saves for the task go through one queue, so they never overtake each
 * other and each carries the RowVersion the previous one returned.
 *
 * Mount it once the task's GET has resolved. To adopt a reloaded task (after a conflict), remount it.
 */
export function useTaskAutosave<K extends AutoSavedTaskKey>({
  facilityId,
  task,
  values,
  rowVersion,
  dataHash,
  onSaved,
  backup = true,
  canSave = true,
  onRejected
}: TaskAutosaveOptions<K>): TaskAutosave<K> {
  const client = useApiClient();
  const backupKey = `${AUTOSAVE_BACKUP_KEY_PREFIX}${facilityId}:${task}`;
  const valuesJson = JSON.stringify(values);

  const latest = useRef(values);
  latest.current = values;
  const accepted = useRef(valuesJson);
  // The last values the BFF refused with 422; sending them again would only be refused again.
  const rejected = useRef<{json: string; errors: FieldErrors} | null>(null);
  const saveAllowed = useRef(canSave);
  saveAllowed.current = canSave;
  const version = useRef(rowVersion);
  const savedHash = useRef(dataHash);
  const actionUnconfirmed = useRef(false);
  const queue = useRef<Promise<unknown>>(Promise.resolve());
  const debounceTimer = useRef<number | undefined>(undefined);
  const retryTimer = useRef<number | undefined>(undefined);
  const firstUnsavedAt = useRef<number | null>(null);
  const attempt = useRef(0);
  const stopped = useRef(false);
  const mounted = useRef(true);

  const [status, setStatus] = useState<AutosaveStatus>({kind: AUTOSAVE_STATUS.saved});
  const [{restored, backupDiscarded}] = useState(() =>
    readBackup<TaskValuesByKey[K]>(backupKey, rowVersion, valuesJson, backup)
  );

  const handleSaved = useStableCallback(onSaved);
  const handleRejected = useStableCallback((errors: FieldErrors) => onRejected?.(errors));

  const report = useStableCallback((next: AutosaveStatus) => {
    if (mounted.current) {
      setStatus(next);
    }
  });

  const isUnsaved = () => JSON.stringify(latest.current) !== accepted.current;

  // Kept until the BFF has accepted the latest values, and rebased on every RowVersion it returns.
  const syncBackup = useStableCallback(() => {
    if (!backup) {
      return;
    }
    if (isUnsaved()) {
      writeBackup(backupKey, latest.current, version.current);
    } else {
      removeBackup(backupKey);
    }
  });

  // One queue per task: every request waits for the one before it, whether it succeeded or not.
  function enqueue<T>(work: () => Promise<T>): Promise<T> {
    const next = queue.current.then(work, work);
    queue.current = next.catch(() => undefined);
    return next;
  }

  const markConflict = useStableCallback(() => {
    stopped.current = true;
    window.clearTimeout(debounceTimer.current);
    window.clearTimeout(retryTimer.current);
    report({kind: AUTOSAVE_STATUS.conflict});
  });

  // 403 or 409: no retry can succeed, so stop, as for a conflict.
  const markBlocked = useStableCallback((errorCode: string | undefined) => {
    stopped.current = true;
    window.clearTimeout(debounceTimer.current);
    window.clearTimeout(retryTimer.current);
    report({kind: AUTOSAVE_STATUS.blocked, errorCode});
  });

  async function sendWithVersion<R extends TaskSaved>(request: (rowVersion: string | null) => Promise<R>): Promise<R> {
    let result: R;
    try {
      result = await request(version.current);
    } catch (error) {
      if (!actionUnconfirmed.current || !isPreconditionFailed(error)) {
        throw error;
      }
      const current = await client.getOnboardingTask(task);
      if (!current.dataHash || current.dataHash !== savedHash.current) {
        throw error;
      }
      actionUnconfirmed.current = false;
      version.current = current.rowVersion;
      syncBackup();
      result = await request(version.current);
    }
    actionUnconfirmed.current = false;
    version.current = result.rowVersion;
    savedHash.current = result.dataHash;
    return result;
  }

  const save = useStableCallback((options: {force?: boolean; keepalive?: boolean} = {}): Promise<void> =>
    enqueue(() => send(options.force === true, options.keepalive === true))
  );

  async function send(force: boolean, keepalive: boolean): Promise<void> {
    if (stopped.current) {
      return;
    }
    const snapshot = latest.current;
    const json = JSON.stringify(snapshot);
    if (!force && json === accepted.current) {
      return;
    }
    // Covers every path that sends: the debounce, saveNow, a retry and the keepalive flush.
    if (!saveAllowed.current) {
      report({kind: AUTOSAVE_STATUS.invalid, errors: {}});
      return;
    }
    if (json === rejected.current?.json) {
      report({kind: AUTOSAVE_STATUS.invalid, errors: rejected.current.errors});
      return;
    }

    report({kind: AUTOSAVE_STATUS.saving});
    try {
      const saved = await sendWithVersion(current => client.saveOnboardingTask(task, snapshot, current, {keepalive}));
      accepted.current = json;
      attempt.current = 0;
      window.clearTimeout(retryTimer.current);
      syncBackup();
      handleSaved(saved.tasks);
      // Edits made while this request was in flight are still unsaved; their own timer sends them.
      report(isUnsaved() ? {kind: AUTOSAVE_STATUS.pending} : {kind: AUTOSAVE_STATUS.saved});
    } catch (error) {
      if (isValidationFailed(error)) {
        // Nothing was saved. The fields show their errors; the next edit saves again.
        rejected.current = {json, errors: error.fieldErrors};
        report({kind: AUTOSAVE_STATUS.invalid, errors: error.fieldErrors});
        handleRejected(error.fieldErrors);
      } else if (isPreconditionFailed(error)) {
        // Another tab or person saved this task. Saving over them would lose their values.
        markConflict();
      } else if (isRefused(error) && !(actionUnconfirmed.current && isWriteLocked(error))) {
        markBlocked(error.errorCode);
      } else if (!mounted.current) {
        // The screen has closed (the unmount flush, or a request still in flight when it closed).
        // No retry: nothing could clear its timer, and a late success would move the RowVersion under
        // the screen the user comes back to. The session backup still holds the edits.
        return;
      } else {
        report({kind: AUTOSAVE_STATUS.retrying});
        const delay = AUTOSAVE_RETRY_DELAYS_MS[Math.min(attempt.current, AUTOSAVE_RETRY_DELAYS_MS.length - 1)];
        attempt.current += 1;
        window.clearTimeout(retryTimer.current);
        retryTimer.current = window.setTimeout(() => {
          void save({force});
        }, delay);
      }
    }
  }

  // Every edit: back it up, then save 1.5 s after the last one, and never later than 10 s after the
  // first unsaved one.
  useEffect(() => {
    if (stopped.current || valuesJson === accepted.current) {
      return;
    }
    if (backup) {
      writeBackup(backupKey, latest.current, version.current);
    }
    if (!canSave) {
      // Nothing to schedule: the values can't be saved until the user fixes them.
      window.clearTimeout(debounceTimer.current);
      firstUnsavedAt.current = null;
      if (mounted.current) {
        setStatus({kind: AUTOSAVE_STATUS.invalid, errors: {}});
      }
      return;
    }
    if (mounted.current) {
      // A field keeps its error while the user corrects it; the next save replaces it.
      setStatus(previous => (previous.kind === AUTOSAVE_STATUS.invalid ? previous : {kind: AUTOSAVE_STATUS.pending}));
    }

    const now = Date.now();
    firstUnsavedAt.current ??= now;
    const waitLeft = AUTOSAVE_MAX_WAIT_MS - (now - firstUnsavedAt.current);
    window.clearTimeout(debounceTimer.current);
    debounceTimer.current = window.setTimeout(() => {
      firstUnsavedAt.current = null;
      void save();
    }, Math.max(0, Math.min(AUTOSAVE_DEBOUNCE_MS, waitLeft)));
  }, [valuesJson, canSave, backup, backupKey, save]);

  const saveNow = useStableCallback((options: {force?: boolean} = {}): Promise<void> => {
    window.clearTimeout(debounceTimer.current);
    firstUnsavedAt.current = null;
    return save(options);
  });

  // Tab hidden or closed: send what is pending with keepalive so it outlives the page. Unmounting
  // without leave() (an in-app route change) sends it too. The component may not touch `document`
  // when embedded, so these listen on window; visibilitychange bubbles there from the document.
  useEffect(() => {
    mounted.current = true;
    const flush = () => {
      window.clearTimeout(debounceTimer.current);
      firstUnsavedAt.current = null;
      void save({keepalive: true});
    };
    window.addEventListener('pagehide', flush);
    window.addEventListener('visibilitychange', flush);
    return () => {
      window.removeEventListener('pagehide', flush);
      window.removeEventListener('visibilitychange', flush);
      window.clearTimeout(retryTimer.current);
      mounted.current = false;
      flush();
    };
  }, [save]);

  // Generic, so not wrapped in useStableCallback (which would erase R). It only reads refs and
  // stable callbacks, so a fresh identity each render is harmless.
  async function runEvidenceAction<R extends TaskSaved>(action: (rowVersion: string | null) => Promise<R>): Promise<R | null> {
    await saveNow();
    if (stopped.current || isUnsaved()) {
      return null;
    }

    let result: R;
    try {
      result = await enqueue(async () => {
        const outcome = await sendWithVersion(action);
        syncBackup();
        handleSaved(outcome.tasks);
        return outcome;
      });
    } catch (error) {
      if (isPreconditionFailed(error)) {
        markConflict();
        return null;
      }
      actionUnconfirmed.current ||= !(error instanceof HttpError);
      throw error;
    }

    await saveNow({force: true});
    return result;
  }

  const leave = useStableCallback(async (): Promise<boolean> => {
    await saveNow();
    return !stopped.current && saveAllowed.current && !isUnsaved();
  });

  const savedValues = useStableCallback((): TaskValuesByKey[K] => JSON.parse(accepted.current));

  const discard = useStableCallback((): TaskValuesByKey[K] => {
    window.clearTimeout(debounceTimer.current);
    window.clearTimeout(retryTimer.current);
    firstUnsavedAt.current = null;
    const saved = savedValues();
    latest.current = saved;
    removeBackup(backupKey);
    if (!stopped.current) {
      report({kind: AUTOSAVE_STATUS.saved});
    }
    return saved;
  });

  return {status, restored, backupDiscarded, saveNow, runEvidenceAction, leave, discard, savedValues};
}

function readBackup<V>(
  key: string,
  rowVersion: string | null,
  currentJson: string,
  enabled: boolean
): {restored: V | null; backupDiscarded: boolean} {
  const none = {restored: null, backupDiscarded: false};
  if (!enabled) {
    return none;
  }

  let stored: StoredBackup | null;
  try {
    const raw = window.sessionStorage.getItem(key);
    stored = raw ? parseBackup(raw) : null;
  } catch {
    // Storage blocked (private mode, a sandboxed host) or an unreadable entry: nothing to restore.
    return none;
  }
  if (!stored) {
    return none;
  }

  if (stored.baseRowVersion !== rowVersion) {
    removeBackup(key);
    return {restored: null, backupDiscarded: true};
  }
  if (JSON.stringify(stored.values) === currentJson) {
    removeBackup(key);
    return none;
  }

  // Written by this hook, for this facility and task, from values of this type.
  return {restored: stored.values as V, backupDiscarded: false};
}

function parseBackup(raw: string): StoredBackup | null {
  const parsed: unknown = JSON.parse(raw);
  if (typeof parsed !== 'object' || parsed === null || !('values' in parsed) || !('baseRowVersion' in parsed)) {
    return null;
  }
  const baseRowVersion = parsed.baseRowVersion;
  return typeof baseRowVersion === 'string' || baseRowVersion === null ? {values: parsed.values, baseRowVersion} : null;
}

function writeBackup(key: string, values: unknown, baseRowVersion: string | null): void {
  try {
    const backup: StoredBackup = {values, baseRowVersion};
    window.sessionStorage.setItem(key, JSON.stringify(backup));
  } catch {
    // Quota or blocked storage: the auto-save itself is unaffected; only reload recovery is lost.
  }
}

function removeBackup(key: string): void {
  try {
    window.sessionStorage.removeItem(key);
  } catch {
    // Blocked storage holds no backup to remove.
  }
}
