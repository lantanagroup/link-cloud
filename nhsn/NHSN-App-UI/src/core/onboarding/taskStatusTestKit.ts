import {QueryClient} from '@tanstack/react-query';
import type {OnboardingTaskKey, OnboardingTaskState} from '../api/contracts';
import {ONBOARDING_TASKS_QUERY_KEY} from '../shared/appConstants';

export function queryClientWithTasks(completed: OnboardingTaskKey[], others: OnboardingTaskState[] = []): QueryClient {
  const client = new QueryClient({defaultOptions: {queries: {retry: false}}});
  const states: OnboardingTaskState[] = [...completed.map(key => ({key, status: 'Complete' as const})), ...others];
  client.setQueryData(ONBOARDING_TASKS_QUERY_KEY, states);
  return client;
}
