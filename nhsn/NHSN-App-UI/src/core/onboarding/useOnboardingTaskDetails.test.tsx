import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {act, renderHook, waitFor} from '@testing-library/react';
import type {ReactNode} from 'react';
import {describe, expect, it, vi} from 'vitest';
import type {ApiClient} from '../api/ApiClient';
import {ApiClientProvider} from '../api/ApiClientContext';
import type {OnboardingTaskDetail} from '../api/contracts';
import {useOnboardingTaskDetails} from './useOnboardingTaskDetails';

const DETAIL: OnboardingTaskDetail = {key: 'Facility', status: 'InProgress', rowVersion: 'AAAA', values: {}, evidence: {}};

function renderDetails(getOnboardingTaskDetails: () => Promise<OnboardingTaskDetail[]>) {
  const client = {getOnboardingTaskDetails: vi.fn(getOnboardingTaskDetails)} as unknown as ApiClient;
  const queryClient = new QueryClient({defaultOptions: {queries: {retry: false}}});
  const wrapper = ({children}: {children: ReactNode}) => (
    <QueryClientProvider client={queryClient}>
      <ApiClientProvider client={client}>{children}</ApiClientProvider>
    </QueryClientProvider>
  );
  return {client, ...renderHook(() => useOnboardingTaskDetails(), {wrapper})};
}

describe('useOnboardingTaskDetails', () => {
  it('is loading until the details arrive, then holds each task by its key', async () => {
    const {result} = renderDetails(async () => [DETAIL]);

    expect(result.current).toMatchObject({loading: true, failed: false});
    expect(result.current.details.size).toBe(0);
    await waitFor(() => expect(result.current).toMatchObject({loading: false, failed: false}));
    expect(result.current.details.get('Facility')).toEqual(DETAIL);
  });

  it('reports a failed read, and reads again on retry', async () => {
    let calls = 0;
    const {client, result} = renderDetails(() => (calls++ === 0 ? Promise.reject(new Error('offline')) : Promise.resolve([DETAIL])));

    await waitFor(() => expect(result.current).toMatchObject({loading: false, failed: true}));
    act(() => result.current.retry());
    await waitFor(() => expect(result.current.details.get('Facility')).toEqual(DETAIL));
    expect(result.current.failed).toBe(false);
    expect(client.getOnboardingTaskDetails).toHaveBeenCalledTimes(2);
  });
});
