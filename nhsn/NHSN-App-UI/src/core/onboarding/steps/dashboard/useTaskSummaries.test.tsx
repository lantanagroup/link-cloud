import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {renderHook, waitFor} from '@testing-library/react';
import type {ReactNode} from 'react';
import {describe, expect, it, vi} from 'vitest';
import type {ApiClient} from '../../../api/ApiClient';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {OnboardingTaskDetail, OnboardingTaskKey} from '../../../api/contracts';
import type {TaskProgress} from '../../taskSteps';
import {useTaskSummaries} from './useTaskSummaries';

const STEP_1_STARTED: TaskProgress = {ehrSelected: true, completed: new Set(), started: new Set(['facility']), attention: new Set()};

function renderSummaries(progress: TaskProgress) {
  const getOnboardingTask = vi.fn(
    async (key: OnboardingTaskKey) =>
      ({key, status: 'InProgress', rowVersion: 'AAAA', values: {timeZone: 'America/New_York', vendor: 'Epic'}, evidence: {}}) as OnboardingTaskDetail
  );
  const client = {getOnboardingTask} as unknown as ApiClient;
  const queryClient = new QueryClient({defaultOptions: {queries: {retry: false}}});
  const wrapper = ({children}: {children: ReactNode}) => (
    <QueryClientProvider client={queryClient}>
      <ApiClientProvider client={client}>{children}</ApiClientProvider>
    </QueryClientProvider>
  );
  return {getOnboardingTask, ...renderHook(() => useTaskSummaries(progress), {wrapper})};
}

describe('useTaskSummaries', () => {
  it('reads only the open tasks from their own endpoints', async () => {
    const {getOnboardingTask, result} = renderSummaries(STEP_1_STARTED);

    await waitFor(() =>
      expect(result.current.get('facility')).toEqual({key: 'dashboard.summary.facilityVendor', values: {vendor: 'Epic', zone: 'America/New York'}})
    );
    expect(getOnboardingTask.mock.calls.map(([key]) => key)).toEqual(['Facility']);
    expect(result.current.get('hsloc')).toEqual({key: 'dashboard.summary.hsloc'});
  });

  it('reads nothing before the task statuses load', () => {
    const {getOnboardingTask, result} = renderSummaries(undefined as unknown as TaskProgress);

    expect(getOnboardingTask).not.toHaveBeenCalled();
    expect(result.current.get('server')).toEqual({key: 'dashboard.summary.server'});
  });
});
