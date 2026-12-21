import {useQuery} from '@tanstack/react-query';
import {useApiClient} from '../api/ApiClientContext';
import type {TaskStatus} from '../fields';
import {taskStatusFor} from '../onboarding/taskProgress';
import {ONBOARDING_TASKS_QUERY_KEY, QUERY_KEYS, type TaskKey} from '../shared/appConstants';

/** A task's status for the Help panel; undefined while the rows load or when they cannot be read. */
export function useTaskStatuses(): (task: TaskKey) => TaskStatus | undefined {
  const api = useApiClient();
  const user = useQuery({queryKey: [QUERY_KEYS.USER_INFO], queryFn: () => api.getUserInfo(), staleTime: Infinity});
  const tasks = useQuery({queryKey: ONBOARDING_TASKS_QUERY_KEY, queryFn: () => api.getOnboardingTasks()});
  const ehrSelected = Boolean(user.data?.vendor);
  return task => taskStatusFor(tasks.data, ehrSelected, task);
}
