import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {act, render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../api/ApiClientContext';
import type {OnboardingTaskState, UserInfoResponse} from '../../api/contracts';
import {HelpProvider} from '../../help';
import bundledCommon from '../../localization/bundled/common.json';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../notifications/NotificationProvider';
import {ROUTE_ID, type RouteId} from '../../routing/constants';
import {ONBOARDING_TASKS_QUERY_KEY} from '../../shared/appConstants';
import {SaveStatusProvider} from '../SaveStatusContext';
import {TaskFooterProvider} from '../TaskFooterHost';
import {TaskLayout} from './TaskLayout';

const router = vi.hoisted(() => ({
  route: {id: 'facility' as RouteId},
  navigate: vi.fn(),
  href: (target: {id: string}) => `/app/${target.id}`
}));
vi.mock('../../routing/RouterProvider', () => ({useRouter: () => router}));

const USER: UserInfoResponse = {
  accessState: 'Allowed',
  email: 'admin@example.invalid',
  name: 'Facility Admin',
  isFacilityAdmin: true,
  isOnboarded: false,
  hasFacility: true,
  facilityName: 'Riverside Regional',
  groups: [],
  availableNavigation: [],
  vendor: 'Epic'
};

const STEP_1_DONE: OnboardingTaskState[] = [
  {key: 'Facility', status: 'Complete'},
  {key: 'Server', status: 'Complete'}
];

function renderLayout(states: OnboardingTaskState[] = [{key: 'Facility', status: 'Complete'}]) {
  const client = new MockApiClient();
  vi.spyOn(client, 'getOnboardingTasks').mockResolvedValue(states);
  const queryClient = new QueryClient({defaultOptions: {queries: {retry: false}}});
  const view = render(
    <QueryClientProvider client={queryClient}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <SaveStatusProvider>
            <HelpProvider>
              <TaskFooterProvider>
                <TaskLayout user={USER}>
                  <h1>Facility Details</h1>
                </TaskLayout>
              </TaskFooterProvider>
            </HelpProvider>
          </SaveStatusProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
  return {...view, queryClient};
}

beforeAll(() => {
  i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
});

beforeEach(() => {
  router.route = {id: ROUTE_ID.FACILITY};
  router.navigate.mockClear();
});

describe('TaskLayout', () => {
  it('frames the task with the header, the task rail and the task itself', async () => {
    renderLayout();
    const rail = await screen.findByRole('navigation', {name: 'Onboarding tasks'});
    expect(screen.getByRole('link', {name: 'Onboarding dashboard'})).toBeTruthy();
    expect(within(screen.getByRole('main')).getByRole('heading', {name: 'Facility Details'})).toBeTruthy();
    expect(rail.compareDocumentPosition(screen.getByRole('main')) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('marks the task on screen and shows the progress from the BFF', async () => {
    renderLayout();
    const rail = await screen.findByRole('navigation', {name: 'Onboarding tasks'});
    expect(within(rail).getByRole('button', {name: /^Facility Details/}).getAttribute('aria-current')).toBe('page');
    const legendItem = (text: string) => within(rail).getByText((_, element) => element?.tagName === 'SPAN' && element.textContent === text);
    expect(legendItem('1 not started')).toBeTruthy();
    expect(legendItem('7 locked')).toBeTruthy();
  });

  it('unlocks the next task as soon as a save completes the one on screen, without a reload', async () => {
    const {queryClient} = renderLayout([]);
    const rail = await screen.findByRole('navigation', {name: 'Onboarding tasks'});
    expect(within(rail).getByRole('button', {name: /^Set Up Server Connection/}).getAttribute('aria-disabled')).toBe('true');

    act(() => queryClient.setQueryData(ONBOARDING_TASKS_QUERY_KEY, [{key: 'Facility', status: 'Complete'}]));

    await vi.waitFor(() =>
      expect(within(rail).getByRole('button', {name: /^Set Up Server Connection/}).getAttribute('aria-disabled')).toBeNull()
    );
  });

  it('opens another task from the rail, and not the one already open', async () => {
    const user = userEvent.setup();
    renderLayout();
    const rail = await screen.findByRole('navigation', {name: 'Onboarding tasks'});

    await user.click(within(rail).getByRole('button', {name: /^Facility Details/}));
    expect(router.navigate).not.toHaveBeenCalled();

    await user.click(within(rail).getByRole('button', {name: /^Set Up Server Connection/}));
    expect(router.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.SERVER}});
  });

  it('says a task is not in the app yet when its screen is not built', async () => {
    const user = userEvent.setup();
    renderLayout(STEP_1_DONE);
    const rail = await screen.findByRole('navigation', {name: 'Onboarding tasks'});

    await user.click(within(rail).getByRole('button', {name: /^Configure Patient of Interest List/}));
    expect(router.navigate).not.toHaveBeenCalled();
    expect(await screen.findByText('This isn’t available in the app yet.')).toBeTruthy();
  });

  it('collapses the rail to icons and back', async () => {
    const user = userEvent.setup();
    renderLayout();
    const rail = await screen.findByRole('navigation', {name: 'Onboarding tasks'});

    await user.click(within(rail).getByRole('button', {name: 'Collapse the task list'}));
    expect(rail.className).toContain('nhsn-link__ds-task-rail--collapsed');
    await user.click(within(rail).getByRole('button', {name: 'Expand the task list'}));
    expect(rail.className).not.toContain('nhsn-link__ds-task-rail--collapsed');
  });
});
