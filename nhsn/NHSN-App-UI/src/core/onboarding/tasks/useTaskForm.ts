import {useEffect, useId, useMemo, useRef, useState, type Dispatch, type RefObject, type SetStateAction} from 'react';
import {useTranslation} from 'react-i18next';
import type {AutoSavedTaskKey, OnboardingTaskState, TaskValuesByKey} from '../../api/contracts';
import type {FieldErrors} from '../../api/http';
import {useSaveStatus} from '../SaveStatusContext';
import {useStableCallback} from '../StepChrome';
import {AUTOSAVE_STATUS, SHOWN_ERRORS_KEY_PREFIX, taskErrorKey} from './constants';
import {SHOW_ISSUE_SCROLL, INVALID_FIELD_SELECTOR, TASK_SUMMARY_SELECTOR} from '../../shared/appConstants';
import {AUTO_SAVED_TASKS} from './registry';
import {hasFormatErrors, REQUIRED_CODE, type TaskCheck, type TaskErrors} from './taskCheck';
import {useTaskAutosave, type TaskAutosave} from './useTaskAutosave';

/** What a task with no client rules yet checks: nothing. The BFF checks every value on save. */
const NO_CLIENT_CHECK: TaskCheck = {errors: {}, missing: []};

interface ShownErrors {
  touched: readonly string[];
  showAll: boolean;
}

const NOTHING_SHOWN: ShownErrors = {touched: [], showAll: false};

export interface TaskFormOptions<K extends AutoSavedTaskKey> {
  facilityId: string;
  task: K;
  /** The values from the task's GET. */
  initialValues: TaskValuesByKey[K];
  rowVersion: string | null;
  dataHash?: string | null;
  onSaved: (tasks: OnboardingTaskState[]) => void;
  /**
   * Bad values only the screen can see, because the task's values can't hold them (a lag typed as
   * 30 hours before it becomes a duration). They block saving and leaving like `validate`'s errors;
   * the screen shows its own message for them.
   */
  screenErrors?: TaskErrors;
  /** Undefined falls back to `tasks.errors.<code>`. */
  errorMessage?: (path: string, code: string) => string | undefined;
}

/** Props for one top-level field; spread what the control takes and adapt the value. */
export interface FieldBinding<T> {
  id: string;
  value: T;
  /** Translated, and only once the user should see it. */
  error?: string;
  /** While typing: the error waits for blur. */
  onChange: (value: T) => void;
  onBlur: () => void;
  /** A finished answer (select, checkbox, yes/no): changes and shows the error at once. */
  onCommit: (value: T) => void;
}

export interface TaskForm<K extends AutoSavedTaskKey> {
  values: TaskValuesByKey[K];
  /** The client rules' outcome for the current values. */
  check: TaskCheck;
  autosave: TaskAutosave<K>;
  /** Put on the element that holds the fields, so a failed leave can focus the first error. */
  rootRef: RefObject<HTMLElement>;
  field: <F extends keyof TaskValuesByKey[K] & string>(name: F) => FieldBinding<TaskValuesByKey[K][F]>;
  /** For rows and nested values. `path` is what changed (`mappings[2]`), so its server errors clear. */
  update: (path: string, change: (values: TaskValuesByKey[K]) => TaskValuesByKey[K]) => void;
  /** Mark a field or row as visited (`mappings[2]` covers every cell in that row). */
  touch: (path: string) => void;
  /** Translated error for a path, if it should be shown now. */
  error: (path: string) => string | undefined;
  /** A bad value the client found, or one the BFF refused that hasn't been edited since. */
  hasBlockingErrors: boolean;
  /** The user tried to leave and was stopped (bad values, or a save that hasn't gone through). */
  showSummary: boolean;
  /**
   * Save and check before leaving. False means stay; the errors are shown and the first is focused.
   * After a conflict or a refusal (412/409/403) nothing here can be saved, so leaving is allowed.
   */
  leave: () => Promise<boolean>;
  showIssues: () => void;
  keepShownErrors: () => void;
  forget: (path: string) => void;
  /** Back to the last saved values. */
  discard: () => void;
}

/**
 * The one way a task screen holds its values. It runs the task's `validate` from the registry on
 * every change, shows errors after blur or a leave attempt, never sends values with a format error,
 * and auto-saves the rest (the BFF keeps an incomplete task as a draft and writes Link once complete).
 *
 * Mount it once the task's GET has resolved; TaskPage does this.
 */
export function useTaskForm<K extends AutoSavedTaskKey>({
  facilityId,
  task,
  initialValues,
  rowVersion,
  dataHash,
  onSaved,
  screenErrors,
  errorMessage
}: TaskFormOptions<K>): TaskForm<K> {
  const {t} = useTranslation(['onboarding']);
  const {markSaved} = useSaveStatus();
  const definition = AUTO_SAVED_TASKS[task];
  const idPrefix = useId();
  const rootRef = useRef<HTMLElement>(null);
  const focusCursor = useRef(0);

  const [values, setValues] = useState(initialValues);
  const [shown, setShown] = useSessionState(definition.backup ? `${SHOWN_ERRORS_KEY_PREFIX}${facilityId}:${task}` : null, NOTHING_SHOWN);
  const [serverErrors, setServerErrors] = useState<TaskErrors>({});
  const [attempted, setAttempted] = useState(false);
  const [leaveRefused, setLeaveRefused] = useState(false);
  const [focusRequest, setFocusRequest] = useState(0);

  // By content, so a screen can pass a fresh object each render.
  const screenErrorsKey = JSON.stringify(screenErrors ?? {});
  const check = useMemo(() => {
    const own = definition.validate?.(values) ?? NO_CLIENT_CHECK;
    return {...own, errors: {...screenErrors, ...own.errors}};
    // screenErrors is tracked through screenErrorsKey.
  }, [definition, values, screenErrorsKey]);
  const missing = useMemo(() => new Set(check.missing), [check]);
  const hasBlockingErrors = hasFormatErrors(check) || Object.keys(serverErrors).length > 0;

  const autosave = useTaskAutosave({
    facilityId,
    task,
    values,
    rowVersion,
    dataHash,
    onSaved: tasks => {
      // The BFF accepted values that included every field it refused before.
      setServerErrors(previous => (Object.keys(previous).length === 0 ? previous : {}));
      markSaved();
      onSaved(tasks);
    },
    backup: definition.backup,
    canSave: !hasFormatErrors(check),
    onRejected: (errors: FieldErrors) => setServerErrors(firstCodes(errors))
  });

  const touch = useStableCallback((path: string) => {
    setShown(previous => (previous.touched.includes(path) ? previous : {...previous, touched: [...previous.touched, path]}));
  });

  // Values an earlier session didn't get saved; the hook reads them once, on its first render.
  const restoredApplied = useRef(false);
  useEffect(() => {
    if (autosave.restored && !restoredApplied.current) {
      restoredApplied.current = true;
      setValues(autosave.restored);
      Object.keys(definition.validate?.(autosave.restored).errors ?? {}).forEach(touch);
    }
  }, [autosave.restored, definition, touch]);

  useEffect(() => {
    if (focusRequest === 0) {
      return;
    }
    const target = nextInvalidTarget(rootRef.current, focusCursor.current++);
    target?.focus();
    target?.scrollIntoView?.(SHOW_ISSUE_SCROLL);
  }, [focusRequest]);

  const isTouched = (path: string) =>
    shown.touched.some(visited => path === visited || path.startsWith(`${visited}.`) || path.startsWith(`${visited}[`));

  const message = (path: string, code: string): string => errorMessage?.(path, code) ?? t(taskErrorKey(code));

  const error = (path: string): string | undefined => {
    const server = serverErrors[path];
    if (server) {
      return message(path, server);
    }
    const code = check.errors[path] ?? (missing.has(path) ? REQUIRED_CODE : undefined);
    return code && (attempted || shown.showAll || isTouched(path)) ? message(path, code) : undefined;
  };

  const update = useStableCallback((path: string, change: (current: TaskValuesByKey[K]) => TaskValuesByKey[K]) => {
    setValues(change);
    // The BFF's verdict was on the old value; the client rules take over until the next save.
    setServerErrors(previous => withoutPath(previous, path));
  });

  const field = <F extends keyof TaskValuesByKey[K] & string>(name: F): FieldBinding<TaskValuesByKey[K][F]> => {
    const set = (value: TaskValuesByKey[K][F]) => update(name, current => ({...current, [name]: value}));
    return {
      id: `${idPrefix}-${name}`,
      value: values[name],
      error: error(name),
      onChange: set,
      onBlur: () => touch(name),
      onCommit: value => {
        set(value);
        touch(name);
      }
    };
  };

  const leave = useStableCallback(async (): Promise<boolean> => {
    setAttempted(true);
    if (hasBlockingErrors) {
      focusCursor.current = 0;
      setFocusRequest(request => request + 1);
      return false;
    }
    const kind = autosave.status.kind;
    if (kind === AUTOSAVE_STATUS.conflict || kind === AUTOSAVE_STATUS.blocked) {
      return true;
    }
    const left = await autosave.leave();
    setLeaveRefused(!left);
    if (!left) {
      setFocusRequest(request => request + 1);
    }
    return left;
  });

  const showIssues = useStableCallback(() => {
    setAttempted(true);
    setShown(previous => ({...previous, showAll: true}));
    setFocusRequest(request => request + 1);
  });

  const keepShownErrors = useStableCallback(() => {
    if (!attempted && !shown.showAll) {
      return;
    }
    const visible = [...Object.keys(serverErrors), ...Object.keys(check.errors), ...check.missing].filter(
      path => error(path) !== undefined
    );
    setShown(previous => ({touched: [...new Set([...previous.touched, ...visible])], showAll: false}));
    setAttempted(false);
  });

  const forget = useStableCallback((path: string) => {
    setShown(previous => ({
      ...previous,
      touched: previous.touched.filter(visited => visited !== path && !visited.startsWith(`${path}.`))
    }));
  });

  const discard = useStableCallback(() => {
    setValues(autosave.discard());
    setShown(NOTHING_SHOWN);
    setServerErrors({});
    setAttempted(false);
    setLeaveRefused(false);
  });

  return {
    values,
    check,
    autosave,
    rootRef,
    field,
    update,
    touch,
    error,
    hasBlockingErrors,
    showSummary: (attempted && hasBlockingErrors) || leaveRefused,
    leave,
    showIssues,
    keepShownErrors,
    forget,
    discard
  };
}

function firstCodes(errors: FieldErrors): TaskErrors {
  const result: TaskErrors = {};
  for (const [path, codes] of Object.entries(errors)) {
    if (codes.length > 0) {
      result[path] = codes[0];
    }
  }
  return result;
}

/** The `cursor`-th invalid field (wrapping), or the summary when none is marked. */
function nextInvalidTarget(root: HTMLElement | null, cursor: number): HTMLElement | null | undefined {
  const invalid = root?.querySelectorAll<HTMLElement>(INVALID_FIELD_SELECTOR) ?? [];
  const field = invalid[cursor % Math.max(invalid.length, 1)];
  return field?.querySelector<HTMLElement>('input') ?? field ?? root?.querySelector<HTMLElement>(TASK_SUMMARY_SELECTOR);
}

function withoutPath(errors: TaskErrors, path: string): TaskErrors {
  const remaining = Object.entries(errors).filter(([key]) => key !== path && !key.startsWith(`${path}.`) && !key.startsWith(`${path}[`));
  return remaining.length === Object.keys(errors).length ? errors : Object.fromEntries(remaining);
}

/** Kept in sessionStorage: never pass a value that can carry patient identifiers. */
export function useSessionState<T>(key: string | null, initial: T): [T, Dispatch<SetStateAction<T>>] {
  const [value, setValue] = useState<T>(() => read(key) ?? initial);
  const written = useRef(value);

  useEffect(() => {
    if (key === null || written.current === value) {
      return;
    }
    written.current = value;
    try {
      window.sessionStorage.setItem(key, JSON.stringify(value));
    } catch {
      // Quota or blocked storage.
    }
  }, [key, value]);

  return [value, setValue];
}

function read<T>(key: string | null): T | null {
  if (key === null) {
    return null;
  }
  try {
    const raw = window.sessionStorage.getItem(key);
    return raw ? (JSON.parse(raw) as T) : null;
  } catch {
    return null;
  }
}
