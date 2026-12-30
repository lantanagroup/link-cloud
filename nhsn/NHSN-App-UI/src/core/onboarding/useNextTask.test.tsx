import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {act, renderHook} from '@testing-library/react';
import i18n from 'i18next';
import type {ReactNode} from 'react';
import {beforeAll, describe, expect, it} from 'vitest';
import {MockApiClient} from '../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../api/ApiClientContext';
import bundledOnboarding from '../localization/bundled/onboarding.json';
import {ROUTE_ID} from '../routing/constants';
import {ONBOARDING_TASKS_QUERY_KEY} from '../shared/appConstants';
import type {TaskId} from './taskSteps';
import {queryClientWithTasks} from './taskStatusTestKit';
import {useNextTask} from './useNextTask';

function renderNext(queryClient: QueryClient, current: TaskId, finished?: boolean) {
  const wrapper = ({children}: {children: ReactNode}) => (
    <QueryClientProvider client={queryClient}>
      <ApiClientProvider client={new MockApiClient()}>{children}</ApiClientProvider>
    </QueryClientProvider>
  );
  return renderHook(() => useNextTask(current, finished), {wrapper}).result;
}

describe('useNextTask', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  it('skips completed tasks to the next unfinished one', () => {
    const next = renderNext(queryClientWithTasks(['Facility', 'Server', 'Hsloc'], [{key: 'Encounter', status: 'InProgress'}]), 'facility');

    expect(next.current).toMatchObject({nextLabel: 'Next: Map Encounter Codes', nextRoute: ROUTE_ID.ENCOUNTER});
  });

  it('names an earlier task as the next unfinished one', () => {
    const next = renderNext(queryClientWithTasks(['Facility', 'Server', 'Hsloc']), 'poi', false);

    expect(next.current).toMatchObject({nextLabel: 'Next unfinished: Map Encounter Codes', nextRoute: ROUTE_ID.ENCOUNTER});
  });

  it('goes home when only tasks without a screen are left', () => {
    const next = renderNext(queryClientWithTasks(['Facility', 'Server', 'Hsloc', 'Encounter']), 'poi');

    expect(next.current).toMatchObject({nextLabel: 'Back to Home', nextShortLabel: 'Back to Home', nextRoute: ROUTE_ID.DASHBOARD});
  });

  it('goes home while the task statuses are unknown', () => {
    expect(renderNext(new QueryClient(), 'hsloc').current.nextRoute).toBe(ROUTE_ID.DASHBOARD);
  });

  it('follows a status change', async () => {
    const queryClient = queryClientWithTasks(['Facility', 'Server']);
    const next = renderNext(queryClient, 'facility');
    expect(next.current.nextRoute).toBe(ROUTE_ID.HSLOC);

    await act(async () => {
      queryClient.setQueryData(
        ONBOARDING_TASKS_QUERY_KEY,
        ['Facility', 'Server', 'Hsloc'].map(key => ({key, status: 'Complete'}))
      );
      await new Promise(resolve => setTimeout(resolve));
    });
    expect(next.current.nextRoute).toBe(ROUTE_ID.ENCOUNTER);
  });
});
