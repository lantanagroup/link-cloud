import {useTranslation} from 'react-i18next';
import {ROUTE_ID, type RouteId} from '../routing/constants';
import {routeForTask} from '../routing/routes';
import {taskProgressOf} from './taskProgress';
import {TASK_IDS, openTasksBeside, type TaskId} from './taskSteps';
import {useOnboardingTasks} from './useOnboardingTasks';

export interface NextTask {
  nextLabel: string;
  nextShortLabel?: string;
  nextRoute: RouteId;
}

export function useNextTask(current: TaskId, finished = true): NextTask {
  const {t} = useTranslation('onboarding');
  const {data} = useOnboardingTasks(false);
  const open = data ? openTasksBeside(current, finished, taskProgressOf(data, true)) : [];
  const next = open.find(task => routeForTask(task) !== undefined);
  const nextRoute = next && routeForTask(next);

  if (!next || !nextRoute) {
    const home = t('tasks.page.backToHome');
    return {nextLabel: home, nextShortLabel: home, nextRoute: ROUTE_ID.DASHBOARD};
  }
  const task = t(`dashboard.tasks.${next}`);
  const earlier = TASK_IDS.indexOf(next) < TASK_IDS.indexOf(current);
  return {nextLabel: earlier ? t('tasks.page.nextUnfinished', {task}) : t('tasks.page.nextTask', {task}), nextRoute};
}
