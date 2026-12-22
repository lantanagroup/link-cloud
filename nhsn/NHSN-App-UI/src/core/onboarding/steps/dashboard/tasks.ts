import type {TaskStatus} from '../../../fields';
import {SUPPORT_KIND, TASK_KEY, TASK_STATUS, type SupportKind} from '../../../shared/appConstants';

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

export const TASK_SUPPORT: Record<TaskId, SupportKind[]> = {
  facility: [],
  server: [SUPPORT_KIND.IT],
  hsloc: [SUPPORT_KIND.IT, SUPPORT_KIND.MAPPING],
  encounter: [SUPPORT_KIND.IT, SUPPORT_KIND.MAPPING],
  poi: [SUPPORT_KIND.IT],
  identity: [SUPPORT_KIND.IT],
  mrn: [SUPPORT_KIND.IT, SUPPORT_KIND.MAPPING],
  test: [],
  status: []
};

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

/** A task the user can open now: Ready, In Progress or Needs Attention. */
export function isOpenStatus(status: TaskStatus | undefined): boolean {
  return status === TASK_STATUS.NONE || status === TASK_STATUS.PROGRESS || status === TASK_STATUS.ATTENTION;
}

/** The first open task (see isOpenStatus) in step order; undefined once everything is complete (AC-DSH-03). */
export function nextTask(progress: TaskProgress): TaskId | undefined {
  return TASK_IDS.find(task => isOpenStatus(taskStatus(task, progress)));
}

export function isStepLocked(step: DashboardStepDef, progress: TaskProgress): boolean {
  return step.tasks.every(task => taskStatus(task, progress) === TASK_STATUS.LOCKED);
}
