import {useEffect, useId, useMemo, useRef, useState, type RefObject} from 'react';
import {useTranslation} from 'react-i18next';
import type {AutoSavedTaskKey, OnboardingTaskState, TaskValuesByKey} from '../../api/contracts';
import type {FieldErrors} from '../../api/http';
import {useSaveStatus} from '../SaveStatusContext';
import {useStableCallback} from '../StepChrome';
import {AUTOSAVE_STATUS, taskErrorKey} from './constants';
import {AUTO_SAVED_TASKS} from './registry';
import {hasFormatErrors, REQUIRED_CODE, type TaskCheck, type TaskErrors} from './taskCheck';
import {useTaskAutosave, type TaskAutosave} from './useTaskAutosave';

/** What a task with no client rules yet checks: nothing. The BFF checks every value on save. */
const NO_CLIENT_CHECK: TaskCheck = {errors: {}, missing: []};

export interface TaskFormOptions<K extends AutoSavedTaskKey> {
  facilityId: string;
  task: K;
  /** The values from the task's GET. */
  initialValues: TaskValuesByKey[K];
  rowVersion: string | null;
  onSaved: (tasks: OnboardingTaskState[]) => void;
  /**
   * Bad values only the screen can see, because the task's values can't hold them (a lag typed as
   * 30 hours before it becomes a duration). They block saving and leaving like `validate`'s errors;
   * the screen shows its own message for them.
   */
  screenErrors?: TaskErrors;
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
  onSaved,
  screenErrors
}: TaskFormOptions<K>): TaskForm<K> {
  const {t} = useTranslation(['onboarding']);
  const {markSaved} = useSaveStatus();
  const definition = AUTO_SAVED_TASKS[task];
  const idPrefix = useId();
  const rootRef = useRef<HTMLElement>(null);

  const [values, setValues] = useState(initialValues);
  const [touched, setTouched] = useState<ReadonlySet<string>>(() => new Set());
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

  // Values an earlier session didn't get saved; the hook reads them once, on its first render.
  const restoredApplied = useRef(false);
  useEffect(() => {
    if (autosave.restored && !restoredApplied.current) {
      restoredApplied.current = true;
      setValues(autosave.restored);
    }
  }, [autosave.restored]);

  useEffect(() => {
    if (focusRequest === 0) {
      return;
    }
    const root = rootRef.current;
    const target =
      root?.querySelector<HTMLElement>('[aria-invalid="true"]') ?? root?.querySelector<HTMLElement>('[data-task-summary]');
    target?.focus();
  }, [focusRequest]);

  const isTouched = (path: string) =>
    [...touched].some(visited => path === visited || path.startsWith(`${visited}.`) || path.startsWith(`${visited}[`));

  const error = (path: string): string | undefined => {
    const server = serverErrors[path];
    if (server) {
      return t(taskErrorKey(server));
    }
    const code = check.errors[path] ?? (missing.has(path) ? REQUIRED_CODE : undefined);
    return code && (attempted || isTouched(path)) ? t(taskErrorKey(code)) : undefined;
  };

  const touch = useStableCallback((path: string) => {
    setTouched(previous => (previous.has(path) ? previous : new Set(previous).add(path)));
  });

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

  const discard = useStableCallback(() => {
    setValues(autosave.discard());
    setTouched(new Set());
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

function withoutPath(errors: TaskErrors, path: string): TaskErrors {
  const remaining = Object.entries(errors).filter(
    ([key]) => key !== path && !key.startsWith(`${path}.`) && !key.startsWith(`${path}[`)
  );
  return remaining.length === Object.keys(errors).length ? errors : Object.fromEntries(remaining);
}
