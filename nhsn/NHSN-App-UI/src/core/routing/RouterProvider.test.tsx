import React, {createRef} from 'react';
import i18n from 'i18next';
import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {act, render, screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {afterEach, beforeAll, describe, expect, it, vi} from 'vitest';
import {ApiClientProvider} from '../api/ApiClientContext';
import type {OnboardingTaskState, UserInfoResponse} from '../api/contracts';
import bundledOnboarding from '../localization/bundled/onboarding.json';
import {NotificationProvider} from '../notifications/NotificationProvider';
import {ONBOARDING_TASKS_QUERY_KEY} from '../shared/appConstants';
import {MockApiClient} from '../../shell/mocks/MockApiClient';
import {NAVIGATION_OUTCOME, ROOT_BASE_URL, ROUTE_ID} from './constants';
import {createHashHistory, createMemoryHistory, type HistoryAdapter, type MemoryHistory} from './history';
import {RouteLink} from './Link';
import {RouterProvider, useLeaveGuard, useRouter, type RouterHandle} from './RouterProvider';

const BASE = '/nhsnlink';
const USER: UserInfoResponse = {
  accessState: 'Allowed',
  email: 'admin@example.invalid',
  name: 'Admin',
  isFacilityAdmin: true,
  isOnboarded: false,
  hasFacility: true,
  facilityId: 'FAC-1',
  groups: [],
  availableNavigation: [],
  vendor: 'Epic'
};
const RETURNING: OnboardingTaskState[] = [
  {key: 'Facility', status: 'InProgress'},
  {key: 'Server', status: 'NotAvailable'}
];

let router: ReturnType<typeof useRouter>;

function Probe({leave, dirty = false}: {leave?: () => Promise<boolean>; dirty?: boolean}) {
  router = useRouter();
  return (
    <>
      <p>route:{router.route.id}</p>
      <RouteLink to={{id: ROUTE_ID.FACILITY}}>Facility link</RouteLink>
      {leave && <Guard leave={leave} dirty={dirty} />}
      <div data-testid="page-box" />
      <div className="nhsn-link__task-layout-rail">
        <div data-testid="rail-box" />
      </div>
    </>
  );
}

function Guard({leave, dirty}: {leave: () => Promise<boolean>; dirty: boolean}) {
  useLeaveGuard(leave, dirty);
  return null;
}

interface SetupOptions {
  leave?: () => Promise<boolean>;
  dirty?: boolean;
}

function setup(path: string, options: SetupOptions = {}) {
  const history: MemoryHistory = createMemoryHistory(path);
  return {history, ...renderRouter(history, BASE, options)};
}

function renderRouter(history: HistoryAdapter, baseUrl: string, options: SetupOptions = {}) {
  const client = new MockApiClient();
  vi.spyOn(client, 'getOnboardingTasks').mockResolvedValue(RETURNING);
  const queryClient = new QueryClient({defaultOptions: {queries: {retry: false}}});
  const onRouteChange = vi.fn();
  const onDirtyChange = vi.fn();
  const handle = createRef<RouterHandle>();
  render(
    <div className="nhsn-link">
    <QueryClientProvider client={queryClient}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <RouterProvider
            baseUrl={baseUrl}
            history={history}
            user={USER}
            onRouteChange={onRouteChange}
            onDirtyChange={onDirtyChange}
            handleRef={handle}>
            <Probe leave={options.leave} dirty={options.dirty} />
          </RouterProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
    </div>
  );
  return {queryClient, onRouteChange, onDirtyChange, handle};
}

const showsRoute = (id: string) => screen.findByText(`route:${id}`);

describe('RouterProvider', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  it('corrects a locked deep link in place and says why', async () => {
    const {history, onRouteChange} = setup(`${BASE}/onboarding/server`);

    await showsRoute(ROUTE_ID.DASHBOARD);
    expect(history.entries()).toEqual([`${BASE}/onboarding`]);
    expect(await screen.findByText('Opens when Facility Details is complete')).toBeTruthy();
    expect(onRouteChange).toHaveBeenCalledWith({id: ROUTE_ID.DASHBOARD, params: undefined, path: `${BASE}/onboarding`});
  });

  it('pushes a navigation and announces the new page', async () => {
    const {history} = setup(`${BASE}/onboarding`);
    await showsRoute(ROUTE_ID.DASHBOARD);

    await act(() => router.navigate({to: {id: ROUTE_ID.FACILITY}}));

    await showsRoute(ROUTE_ID.FACILITY);
    expect(history.entries()).toEqual([`${BASE}/onboarding`, `${BASE}/onboarding/facility`]);
    expect(screen.getByRole('status').textContent).toBe('Facility Details');
  });

  it('stays on the page when the leave guard refuses', async () => {
    const leave = vi.fn().mockResolvedValue(false);
    const {history} = setup(`${BASE}/onboarding/facility`, {leave});
    await showsRoute(ROUTE_ID.FACILITY);

    let outcome: string | undefined;
    await act(async () => {
      outcome = await router.navigate({to: {id: ROUTE_ID.DASHBOARD}});
    });

    expect(outcome).toBe(NAVIGATION_OUTCOME.BLOCKED);
    expect(leave).toHaveBeenCalledTimes(1);
    expect(screen.getByText(`route:${ROUTE_ID.FACILITY}`)).toBeTruthy();
    expect(history.entries()).toEqual([`${BASE}/onboarding/facility`]);
  });

  it('resolves again after the leave guard saves, so a task it unlocked opens', async () => {
    const rendered: {queryClient?: QueryClient} = {};
    const leave = vi.fn(async () => {
      rendered.queryClient?.setQueryData(ONBOARDING_TASKS_QUERY_KEY, [
        {key: 'Facility', status: 'Complete'},
        {key: 'Server', status: 'Ready'}
      ]);
      return true;
    });
    rendered.queryClient = setup(`${BASE}/onboarding/facility`, {leave}).queryClient;
    await showsRoute(ROUTE_ID.FACILITY);

    await act(() => router.navigate({to: {id: ROUTE_ID.SERVER}}));

    await showsRoute(ROUTE_ID.SERVER);
  });

  it('follows Back without asking the leave guard and without a new entry', async () => {
    const leave = vi.fn().mockResolvedValue(true);
    const {history} = setup(`${BASE}/onboarding`, {leave});
    await showsRoute(ROUTE_ID.DASHBOARD);
    await act(() => router.navigate({to: {id: ROUTE_ID.FACILITY}}));
    await showsRoute(ROUTE_ID.FACILITY);
    leave.mockClear();
    leave.mockResolvedValue(false);

    act(() => history.go(-1));

    await showsRoute(ROUTE_ID.DASHBOARD);
    expect(leave).not.toHaveBeenCalled();
    expect(history.entries()).toEqual([`${BASE}/onboarding`, `${BASE}/onboarding/facility`]);
  });

  it('ignores a host path and accepts one of ours from the host', async () => {
    const {handle} = setup(`${BASE}/onboarding`);
    await showsRoute(ROUTE_ID.DASHBOARD);

    await expect(handle.current?.navigate('/patient-safety/home')).resolves.toBe(NAVIGATION_OUTCOME.IGNORED);
    await act(async () => {
      await expect(handle.current?.navigate(`${BASE}/onboarding/facility`)).resolves.toBe(NAVIGATION_OUTCOME.COMMITTED);
    });
    await showsRoute(ROUTE_ID.FACILITY);
  });

  it('lets the host ask the open task to save before it leaves, and reports unsaved edits', async () => {
    const leave = vi.fn().mockResolvedValue(true);
    const {handle, onDirtyChange} = setup(`${BASE}/onboarding/facility`, {leave, dirty: true});
    await showsRoute(ROUTE_ID.FACILITY);

    await act(async () => {
      await expect(handle.current?.canLeave()).resolves.toBe(true);
    });

    expect(leave).toHaveBeenCalledTimes(1);
    await waitFor(() => expect(onDirtyChange).toHaveBeenCalledWith(true));
  });

  it('renders a real link and routes a plain click through navigate()', async () => {
    const user = userEvent.setup();
    const {history} = setup(`${BASE}/onboarding`);
    await showsRoute(ROUTE_ID.DASHBOARD);
    const link = screen.getByRole('link', {name: 'Facility link'});
    expect(link.getAttribute('href')).toBe(`${BASE}/onboarding/facility`);

    await user.click(link);

    await showsRoute(ROUTE_ID.FACILITY);
    expect(history.pathname()).toBe(`${BASE}/onboarding/facility`);
    expect(screen.getByRole('link', {name: 'Facility link'}).getAttribute('aria-current')).toBe('page');
  });
});

describe('RouterProvider in hash routing (the embed default)', () => {
  const HOST_PAGE = '/ps1500/showNHSNLinkAppExternalLink.action';

  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  afterEach(() => window.history.replaceState({}, '', '/'));

  it('restores the screen from the fragment on reload and keeps the host page in the URL as the user moves', async () => {
    window.history.replaceState({}, '', `${HOST_PAGE}#/onboarding/facility`);
    renderRouter(createHashHistory(), ROOT_BASE_URL);

    await showsRoute(ROUTE_ID.FACILITY);
    await act(() => router.navigate({to: {id: ROUTE_ID.DASHBOARD}}));

    await showsRoute(ROUTE_ID.DASHBOARD);
    expect(window.location.pathname).toBe(HOST_PAGE);
    expect(window.location.hash).toBe('#/onboarding');
  });

  it('links with a fragment-only href', async () => {
    window.history.replaceState({}, '', `${HOST_PAGE}#/onboarding`);
    renderRouter(createHashHistory(), ROOT_BASE_URL);

    await showsRoute(ROUTE_ID.DASHBOARD);
    expect(screen.getByRole('link', {name: 'Facility link'}).getAttribute('href')).toBe('#/onboarding/facility');
  });
});

describe('RouterProvider scroll position', () => {
  const scrolledDown = async (options: SetupOptions = {}) => {
    const rendered = setup(`${BASE}/onboarding`, options);
    await showsRoute(ROUTE_ID.DASHBOARD);
    const page = screen.getByTestId('page-box');
    const rail = screen.getByTestId('rail-box');
    page.scrollTop = 400;
    rail.scrollTop = 80;
    return {...rendered, page, rail};
  };

  it('opens the next screen at the top, leaving the task list where it was', async () => {
    const {page, rail} = await scrolledDown();

    await act(async () => void (await router.navigate({to: {id: ROUTE_ID.FACILITY}})));

    expect(page.scrollTop).toBe(0);
    expect(rail.scrollTop).toBe(80);
  });

  it('opens at the top after Back', async () => {
    const {history, page} = await scrolledDown();
    await act(async () => void (await router.navigate({to: {id: ROUTE_ID.FACILITY}})));
    page.scrollTop = 400;

    act(() => history.go(-1));

    await showsRoute(ROUTE_ID.DASHBOARD);
    expect(page.scrollTop).toBe(0);
  });

  it('stays where it is when the screen does not change', async () => {
    const {page} = await scrolledDown();

    await act(async () => void (await router.navigate({to: {id: ROUTE_ID.DASHBOARD}})));

    expect(page.scrollTop).toBe(400);
  });

  it('stays where it is when the move is blocked', async () => {
    const {page} = await scrolledDown({leave: () => Promise.resolve(false)});

    await act(async () => void (await router.navigate({to: {id: ROUTE_ID.FACILITY}})));

    expect(page.scrollTop).toBe(400);
  });

  it('brings the app back into view when the page around it has scrolled past its top', async () => {
    const scrollIntoView = vi.fn();
    const {page} = await scrolledDown();
    const root = page.closest('.nhsn-link') as HTMLElement;
    root.scrollIntoView = scrollIntoView;
    vi.spyOn(root, 'getBoundingClientRect').mockReturnValue({top: -200} as DOMRect);

    await act(async () => void (await router.navigate({to: {id: ROUTE_ID.FACILITY}})));

    expect(scrollIntoView).toHaveBeenCalled();
  });
});
