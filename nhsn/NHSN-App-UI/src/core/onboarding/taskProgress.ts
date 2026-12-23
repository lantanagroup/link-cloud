import type {OnboardingTaskKey, OnboardingTaskState, TaskDisplayStatus} from '../api/contracts';
import type {TaskStatus} from '../fields';
import {STEP_ID, TASK_DISPLAY_STATUS, TASK_KEY} from '../shared/appConstants';
import {taskStatus, type TaskId, type TaskProgress} from './steps/dashboard/tasks';
import type {StepId} from './types';

const TASK_ID_BY_KEY: Record<OnboardingTaskKey, TaskId> = {
  Facility: TASK_KEY.FACILITY,
  Server: TASK_KEY.SERVER,
  Hsloc: 'hsloc',
  Encounter: 'encounter',
  Poi: 'poi',
  Identity: 'identity',
  Mrn: 'mrn',
  Test: 'test',
  Status: 'status'
};

const TASK_KEY_BY_ID = Object.fromEntries(
  Object.entries(TASK_ID_BY_KEY).map(([key, id]) => [id, key])
) as Record<TaskId, OnboardingTaskKey>;

/** The BFF's key for a Dashboard task, as the task routes take it. */
export function taskKeyOf(task: TaskId): OnboardingTaskKey {
  return TASK_KEY_BY_ID[task];
}

export function completedTasks(states: readonly OnboardingTaskState[] | undefined): Set<TaskId> {
  return idsWith(states, status => status === TASK_DISPLAY_STATUS.COMPLETE);
}

/** Saved at least once but not complete (a task reset for re-check or needing attention counts as started). */
export function startedTasks(states: readonly OnboardingTaskState[] | undefined): Set<TaskId> {
  return idsWith(states, status =>
    status === TASK_DISPLAY_STATUS.IN_PROGRESS || status === TASK_DISPLAY_STATUS.RECHECK || status === TASK_DISPLAY_STATUS.NEEDS_ATTENTION
  );
}

/** Started tasks to show as Needs Attention: reset for re-check, or with a failed or out-of-date check. */
export function attentionTasks(states: readonly OnboardingTaskState[] | undefined): Set<TaskId> {
  return idsWith(states, status => status === TASK_DISPLAY_STATUS.RECHECK || status === TASK_DISPLAY_STATUS.NEEDS_ATTENTION);
}

function idsWith(
  states: readonly OnboardingTaskState[] | undefined,
  matches: (status: TaskDisplayStatus) => boolean
): Set<TaskId> {
  return new Set((states ?? []).filter(state => matches(state.status)).map(state => TASK_ID_BY_KEY[state.key]));
}

/** Each task reset for re-check, with the task whose change reset it. */
export function recheckReasons(states: readonly OnboardingTaskState[] | undefined): Map<TaskId, TaskId> {
  return new Map(
    (states ?? []).flatMap(state =>
      state.status === TASK_DISPLAY_STATUS.RECHECK && state.recheckReason ? [[TASK_ID_BY_KEY[state.key], TASK_ID_BY_KEY[state.recheckReason]] as const] : []
    )
  );
}

/** What the Dashboard's rules read: the EHR choice, and which tasks are complete, started or need attention. */
export function taskProgressOf(states: readonly OnboardingTaskState[] | undefined, ehrSelected: boolean): TaskProgress {
  return {ehrSelected, completed: completedTasks(states), started: startedTasks(states), attention: attentionTasks(states)};
}

/** A task's Dashboard status; undefined while the task rows are loading or failed to load. */
export function taskStatusFor(
  states: readonly OnboardingTaskState[] | undefined,
  ehrSelected: boolean,
  task: TaskId
): TaskStatus | undefined {
  return states && taskStatus(task, taskProgressOf(states, ehrSelected));
}

/** The flow step for a task's screen, when it is built. */
export function taskStepId(task: TaskId): StepId | undefined {
  if (task === TASK_KEY.FACILITY) {
    return STEP_ID.FACILITY_INFO;
  }
  if (task === TASK_KEY.SERVER) {
    return STEP_ID.FHIR;
  }
  if (task === TASK_KEY.HSLOC) {
    return STEP_ID.HSLOC;
  }
  return task === TASK_KEY.ENCOUNTER ? STEP_ID.ENCOUNTER : undefined;
}
