import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {fireEvent, render, screen} from '@testing-library/react';
import i18n from 'i18next';
import {afterEach, beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../api/ApiClientContext';
import bundledCommon from '../../localization/bundled/common.json';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {ONBOARDING_TASKS_QUERY_KEY, onboardingTaskQueryKey} from '../../shared/appConstants';
import {TaskPage} from './TaskPage';

function newQueryClient() {
  return new QueryClient({defaultOptions: {queries: {retry: false}}});
}

function renderPage(client: MockApiClient, queryClient = newQueryClient()) {
  render(
    <QueryClientProvider client={queryClient}>
      <ApiClientProvider client={client}>
        <TaskPage task="Server">
          {({task, onSaved}) => (
            <button type="button" onClick={() => onSaved([{key: 'Server', status: 'InProgress'}])}>
              {`loaded ${task.key} ${task.rowVersion ?? 'new'}`}
            </button>
          )}
        </TaskPage>
      </ApiClientProvider>
    </QueryClientProvider>
  );
  return queryClient;
}

describe('TaskPage', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  });

  beforeEach(() => {
    window.localStorage.clear();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('mounts the screen once the task has been read, and records the statuses a save returns', async () => {
    const queryClient = renderPage(new MockApiClient());

    fireEvent.click(await screen.findByRole('button', {name: /^loaded Server/}));

    expect(queryClient.getQueryData(ONBOARDING_TASKS_QUERY_KEY)).toEqual([{key: 'Server', status: 'InProgress'}]);
  });

  it('reads the task again on every visit instead of mounting on a cached copy', async () => {
    const client = new MockApiClient();
    const fresh = await client.getOnboardingTask('Server');
    const queryClient = newQueryClient();
    queryClient.setQueryData(onboardingTaskQueryKey('Server'), {...fresh, rowVersion: 'stale'});
    const read = vi.spyOn(client, 'getOnboardingTask').mockResolvedValue({...fresh, rowVersion: 'fresh'});

    renderPage(client, queryClient);

    expect(await screen.findByRole('button', {name: 'loaded Server fresh'})).toBeTruthy();
    expect(screen.queryByRole('button', {name: 'loaded Server stale'})).toBeNull();
    expect(read).toHaveBeenCalledTimes(1);
  });

  it('says the task could not be loaded when the read fails, and reads it again on Reload', async () => {
    const client = new MockApiClient();
    const fresh = await client.getOnboardingTask('Server');
    const read = vi.spyOn(client, 'getOnboardingTask').mockRejectedValueOnce(new Error('offline')).mockResolvedValue(fresh);

    renderPage(client);

    expect(await screen.findByText("This task couldn't be loaded.")).toBeTruthy();
    fireEvent.click(screen.getByRole('button', {name: 'Reload'}));

    expect(await screen.findByRole('button', {name: /^loaded Server/})).toBeTruthy();
    expect(read).toHaveBeenCalledTimes(2);
  });
});
