import {useQueries} from '@tanstack/react-query';
import {useApiClient} from '../api/ApiClientContext';
import type {AutoSavedTaskKey, OnboardingTaskDetail} from '../api/contracts';
import {onboardingTaskQueryKey} from '../shared/appConstants';

/** Several tasks' values and evidence, each read from its own task endpoint through the cache entry its task page uses. */
export function useOnboardingTaskDetails(tasks: readonly AutoSavedTaskKey[]): ReadonlyMap<AutoSavedTaskKey, OnboardingTaskDetail | undefined> {
  const api = useApiClient();
  const results = useQueries({
    queries: tasks.map(task => ({
      queryKey: onboardingTaskQueryKey(task),
      queryFn: (): Promise<OnboardingTaskDetail> => api.getOnboardingTask(task)
    }))
  });
  return new Map(tasks.map((task, index) => [task, results[index]?.data]));
}
