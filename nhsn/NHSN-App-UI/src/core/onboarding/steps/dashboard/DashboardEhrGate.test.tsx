import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {EhrVendor} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {ROUTE_ID} from '../../../routing/constants';
import {SaveStatusProvider} from '../../SaveStatusContext';
import {DashboardEhrGate} from './DashboardEhrGate';

const router = vi.hoisted(() => ({navigate: vi.fn()}));
vi.mock('../../../routing/RouterProvider', () => ({useRouter: () => router}));

function renderGate(vendor?: EhrVendor, client = new MockApiClient()) {
  const queryClient = new QueryClient({defaultOptions: {queries: {retry: false}}});
  const tree = (current?: EhrVendor) => (
    <QueryClientProvider client={queryClient}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <SaveStatusProvider>
            <DashboardEhrGate vendor={current} />
          </SaveStatusProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
  const {rerender} = render(tree(vendor));
  return (current?: EhrVendor) => rerender(tree(current));
}

beforeAll(() => {
  i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
});

beforeEach(() => {
  router.navigate.mockClear();
  window.localStorage.clear();
});

describe('DashboardEhrGate', () => {
  it('asks for the EHR system, and keeps Start setup disabled with the reason until one is chosen', async () => {
    renderGate();
    expect(screen.getByRole('region', {name: 'Select your EHR system'})).toBeTruthy();
    expect(screen.getByText('Before you start')).toBeTruthy();
    expect(await screen.findByRole('radio', {name: 'Epic'})).toBeTruthy();
    expect(screen.getByRole('radio', {name: 'Cerner'})).toBeTruthy();

    const start = screen.getByRole('button', {name: 'Start setup'}) as HTMLButtonElement;
    expect(start.disabled).toBe(true);
    expect(document.getElementById(start.getAttribute('aria-describedby') ?? '')?.textContent).toContain('Choose the EHR that holds your patient records');
  });

  it('does not save the EHR system when one is picked, only when Start setup is clicked', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    let finish: () => void = () => undefined;
    const select = vi.spyOn(client, 'selectVendor').mockImplementation(() => new Promise(resolve => (finish = () => resolve([]))));
    const update = renderGate(undefined, client);

    await user.click(await screen.findByRole('radio', {name: 'Epic'}));
    expect(select).not.toHaveBeenCalled();
    expect((screen.getByRole('radio', {name: 'Epic'}) as HTMLInputElement).checked).toBe(true);

    await user.click(screen.getByRole('button', {name: 'Start setup'}));
    expect(select).toHaveBeenCalledWith('Epic');
    expect(screen.getAllByText('Saving Epic as your EHR system…').length).toBeGreaterThan(0);
    expect(document.querySelector('.nhsn-link__toast-stack--fixed')).toBeTruthy();
    expect((screen.getByRole('radio', {name: 'Cerner'}) as HTMLInputElement).disabled).toBe(true);
    expect(router.navigate).not.toHaveBeenCalled();

    finish();
    expect(await screen.findByText('EHR system set to Epic. Worksheets and instructions are tailored to Epic.')).toBeTruthy();
    expect(router.navigate).not.toHaveBeenCalled();

    update('Epic');
    expect(router.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.FACILITY}});
  });

  it('moves between EHR systems with the arrow keys without saving', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const select = vi.spyOn(client, 'selectVendor');
    renderGate(undefined, client);

    vi.stubGlobal('CSS', {escape: (value: string) => value});
    (await screen.findByRole('radio', {name: 'Epic'})).focus();
    await user.keyboard('{ArrowRight}');
    expect((screen.getByRole('radio', {name: 'Cerner'}) as HTMLInputElement).checked).toBe(true);
    expect(select).not.toHaveBeenCalled();
    expect(router.navigate).not.toHaveBeenCalled();
  });

  it('starts with Facility Details once an EHR system is chosen', async () => {
    const user = userEvent.setup();
    renderGate('Epic');
    expect((await screen.findByRole('radio', {name: 'Epic'}) as HTMLInputElement).checked).toBe(true);

    await user.click(screen.getByRole('button', {name: 'Start setup'}));
    expect(router.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.FACILITY}});
  });

  it('does not save again when the chosen EHR system is picked', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const select = vi.spyOn(client, 'selectVendor');
    renderGate('Epic', client);

    await user.click(await screen.findByRole('radio', {name: 'Epic'}));
    await user.click(screen.getByRole('button', {name: 'Start setup'}));
    expect(select).not.toHaveBeenCalled();
    expect(router.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.FACILITY}});
  });
});
