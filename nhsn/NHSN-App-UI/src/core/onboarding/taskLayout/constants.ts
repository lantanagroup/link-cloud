import type {TaskStatus} from '../../fields';
import {TASK_STATUS} from '../../shared/appConstants';

export const RAIL_STATUS_LABEL_KEY: Record<TaskStatus, string> = {
  [TASK_STATUS.LOCKED]: 'onboarding:dashboard.status.locked',
  [TASK_STATUS.NONE]: 'onboarding:taskRail.status.none',
  [TASK_STATUS.PROGRESS]: 'onboarding:dashboard.status.progress',
  [TASK_STATUS.ERRORS]: 'onboarding:dashboard.status.errors',
  [TASK_STATUS.ATTENTION]: 'onboarding:dashboard.status.attention',
  [TASK_STATUS.DONE]: 'onboarding:dashboard.status.complete'
};

export const RAIL_LEGEND: ReadonlyArray<{id: string; statuses: readonly TaskStatus[]; labelKey: string}> = [
  {id: 'progress', statuses: [TASK_STATUS.PROGRESS, TASK_STATUS.ERRORS], labelKey: 'onboarding:taskRail.legend.progress'},
  {id: 'attention', statuses: [TASK_STATUS.ATTENTION], labelKey: 'onboarding:taskRail.legend.attention'},
  {id: 'none', statuses: [TASK_STATUS.NONE], labelKey: 'onboarding:taskRail.legend.none'},
  {id: 'locked', statuses: [TASK_STATUS.LOCKED], labelKey: 'onboarding:taskRail.legend.locked'}
];

export const RAIL_ALL_DONE_ID = 'allDone';
