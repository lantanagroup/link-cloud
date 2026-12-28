import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {renderHook, waitFor} from '@testing-library/react';
import type {ReactNode} from 'react';
import {describe, expect, it, vi} from 'vitest';
import type {ApiClient} from '../../../api/ApiClient';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {OnboardingTaskDetail} from '../../../api/contracts';
import {useTaskSummaries} from './useTaskSummaries';

const FACILITY_DETAIL = {
  key: 'Facility',
  status: 'InProgress',
  rowVersion: 'AAAA',
  values: {timeZone: 'America/New_York', vendor: 'Epic'},
  evidence: {}
} as OnboardingTaskDetail;

function renderSummaries() {
  const getOnboardingTaskDetails = vi.fn(async () => [FACILITY_DETAIL]);
  const getOnboardingTask = vi.fn();
  const client = {getOnboardingTaskDetails, getOnboardingTask} as unknown as ApiClient;
  const queryClient = new QueryClient({defaultOptions: {queries: {retry: false}}});
  const wrapper = ({children}: {children: ReactNode}) => (
    <QueryClientProvider client={queryClient}>
      <ApiClientProvider client={client}>{children}</ApiClientProvider>
    </QueryClientProvider>
  );
  return {getOnboardingTaskDetails, getOnboardingTask, ...renderHook(() => useTaskSummaries(), {wrapper})};
}

describe('useTaskSummaries', () => {
  it('reads every open task in one call instead of one call per task', async () => {
    const {getOnboardingTaskDetails, getOnboardingTask, result} = renderSummaries();

    await waitFor(() =>
      expect(result.current.get('facility')).toEqual({key: 'dashboard.summary.facilityVendor', values: {vendor: 'Epic', zone: 'America/New York'}})
    );
    expect(getOnboardingTaskDetails).toHaveBeenCalledTimes(1);
    expect(getOnboardingTask).not.toHaveBeenCalled();
  });

  it('says what a task asks for when the BFF left it out', async () => {
    const {result} = renderSummaries();

    await waitFor(() => expect(result.current.get('facility')?.key).toBe('dashboard.summary.facilityVendor'));
    expect(result.current.get('hsloc')).toEqual({key: 'dashboard.summary.hsloc'});
  });
});
