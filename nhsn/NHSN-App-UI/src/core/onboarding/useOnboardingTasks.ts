import {useQuery} from '@tanstack/react-query';
import {useApiClient} from '../api/ApiClientContext';
import {ONBOARDING_TASKS_QUERY_KEY} from '../shared/appConstants';

/** Every task's status from the BFF, shared by the router's guards and the Dashboard through one cache entry. */
export function useOnboardingTasks(enabled = true) {
  const api = useApiClient();
  return useQuery({
    queryKey: ONBOARDING_TASKS_QUERY_KEY,
    queryFn: () => api.getOnboardingTasks(),
    enabled
  });
}
