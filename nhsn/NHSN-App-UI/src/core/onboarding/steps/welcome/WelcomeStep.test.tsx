import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import {HelpProvider} from '../../../help';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {ROUTE_ID} from '../../../routing/constants';
import {WelcomeStep} from './WelcomeStep';

const stub = vi.hoisted(() => ({navigate: vi.fn()}));

vi.mock('../../../routing/RouterProvider', () => ({useRouter: () => ({navigate: stub.navigate})}));

/** The Welcome step opens the shared Help panel, which reads tasks and downloads through the API client. */
function renderWelcome() {
  const client = new QueryClient({defaultOptions: {queries: {retry: false}}});
  return render(
    <QueryClientProvider client={client}>
      <ApiClientProvider client={new MockApiClient()}>
        <NotificationProvider>
          <HelpProvider>
            <WelcomeStep />
          </HelpProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
}

describe('WelcomeStep', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  beforeEach(() => {
    stub.navigate.mockClear();
  });

  it('renders the title and the three expert kinds', () => {
    renderWelcome();

    expect(screen.getByRole('heading', {level: 1, name: 'Welcome to dQM Onboarding via NHSNLink'})).toBeTruthy();
    expect(screen.getByText('Needs EHR Mapping Analyst')).toBeTruthy();
    expect(screen.getByText('Needs IT/EHR technical staff')).toBeTruthy();
    expect(screen.getByText('Needs Clinical or Data Quality Analyst')).toBeTruthy();
  });

  it('goes to the dashboard from Get Started', async () => {
    renderWelcome();

    await userEvent.setup().click(screen.getByRole('button', {name: 'Get Started'}));

    expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.DASHBOARD}});
  });

  it('opens the help drawer from Help and from a Learn more chip, and closes it with Close or Escape', async () => {
    const user = userEvent.setup();
    renderWelcome();
    const drawer = () => document.querySelector('.nhsn-link__ds-drawer');
    const isOpen = () => drawer() !== null;

    expect(isOpen()).toBe(false);
    await user.click(screen.getByRole('button', {name: 'Help'}));
    expect(isOpen()).toBe(true);

    await user.click(screen.getByRole('button', {name: 'Close'}));
    expect(isOpen()).toBe(false);

    await user.click(screen.getByRole('button', {name: 'Help'}));
    await user.keyboard('{Escape}');
    expect(isOpen()).toBe(false);

    await user.click(screen.getByRole('button', {name: 'Learn more: Collecting information'}));
    expect(isOpen()).toBe(true);
    expect(screen.getByRole('tab', {name: 'Worksheets and instructions', selected: true})).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Learn more: Identify your experts'}));
    expect(screen.getByRole('tab', {name: 'Your experts', selected: true})).toBeTruthy();
  });
});
