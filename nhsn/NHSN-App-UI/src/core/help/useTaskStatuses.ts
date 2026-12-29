import {useQuery} from '@tanstack/react-query';
import {useApiClient} from '../api/ApiClientContext';
import type {TaskStatus} from '../fields';
import {taskStatusFor} from '../onboarding/taskProgress';
import {ONBOARDING_TASKS_QUERY_KEY, type TaskKey} from '../shared/appConstants';
import {useUserInfo} from './useUserInfo';

/** A task's status for the Help panel; undefined while the rows load or when they cannot be read. */
export function useTaskStatuses(): (task: TaskKey) => TaskStatus | undefined {
  const api = useApiClient();
  const user = useUserInfo();
  const tasks = useQuery({queryKey: ONBOARDING_TASKS_QUERY_KEY, queryFn: () => api.getOnboardingTasks()});
  const ehrSelected = Boolean(user.data?.vendor);
  return task => taskStatusFor(tasks.data, ehrSelected, task);
}
