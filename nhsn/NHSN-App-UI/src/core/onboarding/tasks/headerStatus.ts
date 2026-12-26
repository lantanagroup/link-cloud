import {CHIP_TONE, TASK_IN_PROGRESS, TASK_STATUS} from '../../shared/appConstants';
import type {ChipTone, TaskStatus} from '../../shared/appConstants';
import type {TaskDisplayStatus} from '../../api/contracts';
import {TASK_STATUS_CHIP} from './constants';

export interface HeaderStatus {
  status: TaskStatus;
  labelKey: string;
  tone?: ChipTone;
}

export interface HeaderStatusInput {
  taskStatus: TaskDisplayStatus;
  edited: boolean;
  ready: boolean;
  errorCount: number;
}

/** The task page header's status chip: the saved status, or what editing a completed task or errors in a started one change it to. */
export function headerStatus({taskStatus, edited, ready, errorCount}: HeaderStatusInput): HeaderStatus {
  if (edited) {
    return ready
      ? {status: TASK_STATUS.PROGRESS, labelKey: 'tasks.status.editing'}
      : {status: TASK_STATUS.ATTENTION, labelKey: 'dashboard.status.attention'};
  }
  if (taskStatus === TASK_IN_PROGRESS && errorCount > 0) {
    return {status: TASK_STATUS.PROGRESS, labelKey: 'tasks.status.errorsToFix', tone: CHIP_TONE.DANGER};
  }
  return TASK_STATUS_CHIP[taskStatus];
}
