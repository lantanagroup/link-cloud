import type {TaskRailGroup, TaskRailProgress, TaskStatus} from '../../fields';
import {TASK_STATUS} from '../../shared/appConstants';
import {DASHBOARD_STEPS, TASK_IDS, taskStatus, type TaskId, type TaskProgress} from '../taskSteps';
import {RAIL_ALL_DONE_ID, RAIL_LEGEND, RAIL_STATUS_LABEL_KEY} from './constants';

type Translate = (key: string, options?: Record<string, unknown>) => string;

function statusLabel(task: TaskId, status: TaskStatus, rechecks: ReadonlyMap<TaskId, TaskId>, t: Translate): string {
  if (status === TASK_STATUS.LOCKED) {
    return t(`dashboard.requires.${task}`);
  }
  const changed = rechecks.get(task);
  return changed ? t(`dashboard.recheck.${task}`, {changed: t(`dashboard.tasks.${changed}`)}) : t(RAIL_STATUS_LABEL_KEY[status]);
}

export function taskRailGroups(progress: TaskProgress, rechecks: ReadonlyMap<TaskId, TaskId>, t: Translate): TaskRailGroup[] {
  return DASHBOARD_STEPS.map(def => {
    const tasks = def.tasks.map(task => ({task, status: taskStatus(task, progress)}));
    const complete = tasks.filter(({status}) => status === TASK_STATUS.DONE).length;
    const stepLocked = tasks.every(({status}) => status === TASK_STATUS.LOCKED);
    return {
      id: String(def.step),
      number: def.step,
      title: t('taskRail.groupTitle', {step: def.step, title: t(`dashboard.steps.${def.step}.title`)}),
      countLabel: t('taskRail.groupCount', {complete, total: def.tasks.length}),
      lockedReason: stepLocked ? t(`dashboard.lockedReason.${def.step}`) : undefined,
      tasks: tasks.map(({task, status}) => ({
        id: task,
        label: t(`dashboard.tasks.${task}`),
        status,
        statusLabel: statusLabel(task, status, rechecks, t)
      }))
    };
  });
}

export function taskRailProgress(progress: TaskProgress, t: Translate): TaskRailProgress {
  const statuses = TASK_IDS.map(task => taskStatus(task, progress));
  const complete = statuses.filter(status => status === TASK_STATUS.DONE).length;
  const legend =
    complete === TASK_IDS.length
      ? [{id: RAIL_ALL_DONE_ID, label: t('taskRail.legend.allDone')}]
      : RAIL_LEGEND.map(({id, statuses: counted, labelKey}) => ({
          id,
          count: statuses.filter(status => counted.includes(status)).length,
          label: t(labelKey)
        })).filter(item => item.count > 0);
  return {title: t('taskRail.progress'), complete, total: TASK_IDS.length, label: t('taskRail.complete'), legend};
}
