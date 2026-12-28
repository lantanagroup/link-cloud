import {useQuery} from '@tanstack/react-query';
import {useApiClient} from '../api/ApiClientContext';
import {ONBOARDING_TASK_DETAILS_QUERY_KEY} from '../shared/appConstants';
import type {TaskDetailsState} from './types';

/** Every open task's values and evidence, read in one call; locked tasks and Test and Status are absent. */
export function useOnboardingTaskDetails(): TaskDetailsState {
  const api = useApiClient();
  const query = useQuery({
    queryKey: ONBOARDING_TASK_DETAILS_QUERY_KEY,
    queryFn: () => api.getOnboardingTaskDetails()
  });
  const failed = query.isError && !query.isFetching;
  return {
    details: new Map((query.data ?? []).map(detail => [detail.key, detail])),
    loading: !failed && query.data === undefined,
    failed,
    retry: () => void query.refetch()
  };
}
