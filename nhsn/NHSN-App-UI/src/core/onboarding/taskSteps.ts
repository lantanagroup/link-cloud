import type {TFunction} from 'i18next';
import type {TaskStatus} from '../fields';
import {TASK_KEY, TASK_STATUS} from '../shared/appConstants';

export const TASK_IDS = [
  TASK_KEY.FACILITY,
  TASK_KEY.SERVER,
  TASK_KEY.HSLOC,
  TASK_KEY.ENCOUNTER,
  TASK_KEY.POI,
  TASK_KEY.IDENTITY,
  TASK_KEY.MRN,
  TASK_KEY.TEST,
  TASK_KEY.STATUS
] as const;
export type TaskId = (typeof TASK_IDS)[number];

export function isTaskId(value: string): value is TaskId {
  return (TASK_IDS as readonly string[]).includes(value);
}

export type DashboardStepNumber = 1 | 2 | 3;

export interface DashboardStepDef {
  step: DashboardStepNumber;
  ordered: boolean;
  tasks: TaskId[];
}

export const DASHBOARD_STEPS: DashboardStepDef[] = [
  {step: 1, ordered: true, tasks: [TASK_KEY.FACILITY, TASK_KEY.SERVER]},
  {step: 2, ordered: false, tasks: [TASK_KEY.HSLOC, TASK_KEY.ENCOUNTER, TASK_KEY.POI, TASK_KEY.IDENTITY, TASK_KEY.MRN]},
  {step: 3, ordered: true, tasks: [TASK_KEY.TEST, TASK_KEY.STATUS]}
];

export function taskStepOf(task: TaskId): DashboardStepDef {
  return DASHBOARD_STEPS.find(def => def.tasks.includes(task)) ?? DASHBOARD_STEPS[0];
}

export function taskOverline(t: TFunction<'onboarding'>, task: TaskId): string {
  const {step} = taskStepOf(task);
  return t('tasks.page.overline', {step, title: t(`dashboard.steps.${step}.title`)});
}

export interface TaskProgress {
  ehrSelected: boolean;
  completed: ReadonlySet<TaskId>;
  started: ReadonlySet<TaskId>;
  /** Started tasks the BFF flags: reset for re-check, or a failed or out-of-date check. */
  attention: ReadonlySet<TaskId>;
}

const STEP_2_TASKS = DASHBOARD_STEPS[1].tasks;

export function isTaskAvailable(task: TaskId, {ehrSelected, completed}: TaskProgress): boolean {
  const step1Done = completed.has(TASK_KEY.FACILITY) && completed.has(TASK_KEY.SERVER);
  switch (task) {
    case TASK_KEY.FACILITY:
      return ehrSelected;
    case TASK_KEY.SERVER:
      return completed.has(TASK_KEY.FACILITY);
    case TASK_KEY.TEST:
      return STEP_2_TASKS.every(t => completed.has(t));
    case TASK_KEY.STATUS:
      return completed.has(TASK_KEY.TEST);
    default:
      return step1Done;
  }
}

export function taskStatus(task: TaskId, progress: TaskProgress): TaskStatus {
  if (progress.completed.has(task)) {
    return TASK_STATUS.DONE;
  }
  if (!isTaskAvailable(task, progress)) {
    return TASK_STATUS.LOCKED;
  }
  if (progress.attention.has(task)) {
    return TASK_STATUS.ATTENTION;
  }
  return progress.started.has(task) ? TASK_STATUS.PROGRESS : TASK_STATUS.NONE;
}

/** A task the user can open now: Ready, In Progress, Errors to fix or Needs Attention. */
export function isOpenStatus(status: TaskStatus | undefined): boolean {
  return status === TASK_STATUS.NONE || isStartedStatus(status);
}

/** An open task the user has already worked on. */
export function isStartedStatus(status: TaskStatus | undefined): boolean {
  return status === TASK_STATUS.PROGRESS || status === TASK_STATUS.ERRORS || status === TASK_STATUS.ATTENTION;
}

/** Where to resume, in step order: a task with something to fix, then one in progress, then the first Ready one; undefined once everything is complete. */
export function nextTask(progress: TaskProgress): TaskId | undefined {
  const statuses = TASK_IDS.map(task => ({task, status: taskStatus(task, progress)}));
  const first = (...wanted: TaskStatus[]) => statuses.find(entry => wanted.includes(entry.status))?.task;
  return first(TASK_STATUS.ATTENTION, TASK_STATUS.ERRORS) ?? first(TASK_STATUS.PROGRESS) ?? first(TASK_STATUS.NONE);
}

export function openTasksBeside(current: TaskId, finished: boolean, progress: TaskProgress): TaskId[] {
  const completed = new Set(progress.completed);
  if (finished) {
    completed.add(current);
  } else {
    completed.delete(current);
  }
  const updated = {...progress, completed};
  return TASK_IDS.filter(task => task !== current && isOpenStatus(taskStatus(task, updated)));
}

export function isStepLocked(step: DashboardStepDef, progress: TaskProgress): boolean {
  return step.tasks.every(task => taskStatus(task, progress) === TASK_STATUS.LOCKED);
}
