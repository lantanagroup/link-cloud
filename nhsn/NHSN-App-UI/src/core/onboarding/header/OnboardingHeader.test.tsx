import type {ReactNode} from 'react';
import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../api/ApiClientContext';
import type {UserInfoResponse} from '../../api/contracts';
import {HelpProvider} from '../../help';
import bundledCommon from '../../localization/bundled/common.json';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../notifications/NotificationProvider';
import {ROUTE_ID, type RouteId} from '../../routing/constants';
import {SaveStatusProvider, useSaveStatus} from '../SaveStatusContext';
import {OnboardingHeader} from './OnboardingHeader';

const router = vi.hoisted(() => ({
  route: {id: 'dashboard' as RouteId},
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

function MarkSaved() {
  const {markSaved} = useSaveStatus();
  return (
    <button type="button" onClick={markSaved}>
      Save something
    </button>
  );
}

function renderHeader(user: UserInfoResponse = USER, extra?: ReactNode) {
  const client = new QueryClient({defaultOptions: {queries: {retry: false}}});
  return render(
    <QueryClientProvider client={client}>
      <ApiClientProvider client={new MockApiClient()}>
        <NotificationProvider>
          <SaveStatusProvider>
            <HelpProvider>
              <OnboardingHeader user={user} />
              {extra}
            </HelpProvider>
          </SaveStatusProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
}

beforeAll(() => {
  i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
});

beforeEach(() => {
  router.route = {id: ROUTE_ID.DASHBOARD};
  router.navigate.mockClear();
});

describe('OnboardingHeader', () => {
  it('on the Dashboard leads with the facility and shows the EHR, Summary and Help', () => {
    renderHeader();
    expect(screen.getByText('Riverside Regional')).toBeTruthy();
    expect(screen.queryByRole('navigation')).toBeNull();
    expect(screen.queryByRole('link', {name: 'Onboarding dashboard'})).toBeNull();
    expect(screen.getByRole('button', {name: 'Change EHR system, currently Epic'})).toBeTruthy();
    expect(screen.getByRole('link', {name: 'Configuration summary'})).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Help'})).toBeTruthy();
  });

  it('on a task page leads with the back link, which returns to the Dashboard', async () => {
    const user = userEvent.setup();
    router.route = {id: ROUTE_ID.FACILITY};
    renderHeader();

    const where = screen.getByRole('navigation', {name: 'You are here'});
    const back = within(where).getByRole('link', {name: 'Onboarding dashboard'});
    expect(back.getAttribute('href')).toBe(`/app/${ROUTE_ID.DASHBOARD}`);

    await user.click(back);
    expect(router.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.DASHBOARD}});
  });

  it('links to the configuration summary, showing "Summary"', async () => {
    const user = userEvent.setup();
    renderHeader();
    const summary = screen.getByRole('link', {name: 'Configuration summary'});
    expect(summary.textContent).toBe('Summary');
    expect(summary.getAttribute('href')).toBe(`/app/${ROUTE_ID.SUMMARY}`);

    await user.click(summary);
    expect(router.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.SUMMARY}});
  });

  it('leaves out the EHR and the summary until an EHR is chosen', () => {
    renderHeader({...USER, vendor: undefined});
    expect(screen.queryByRole('button', {name: /Change EHR/})).toBeNull();
    expect(screen.queryByRole('link', {name: 'Configuration summary'})).toBeNull();
  });

  it('opens the Help panel', async () => {
    const user = userEvent.setup();
    renderHeader();
    await user.click(screen.getByRole('button', {name: 'Help'}));
    expect(screen.getByRole('dialog', {name: 'Help'})).toBeTruthy();
  });

  it('opens the EHR pop-up from Change, and has no facility name control', async () => {
    const user = userEvent.setup();
    renderHeader();

    await user.click(screen.getByRole('button', {name: 'Change EHR system, currently Epic'}));
    expect(screen.getByRole('dialog', {name: 'Change your EHR system'})).toBeTruthy();
    await user.click(screen.getByRole('button', {name: 'Cancel'}));
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.queryByRole('button', {name: /facility name/i})).toBeNull();
  });

  it('shows no save time until something is saved, then the time of the last save', async () => {
    const user = userEvent.setup();
    renderHeader(USER, <MarkSaved />);
    expect(screen.queryByText(/^Saved /)).toBeNull();

    await user.click(screen.getByRole('button', {name: 'Save something'}));
    expect(screen.getByText(/^Saved \d{2}:\d{2}$/)).toBeTruthy();
  });
});
