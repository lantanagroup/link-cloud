import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../api/ApiClientContext';
import bundledCommon from '../../localization/bundled/common.json';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../notifications/NotificationProvider';
import {ONBOARDING_TASKS_QUERY_KEY} from '../../shared/appConstants';
import {EhrDialog} from './EhrDialog';

function renderDialog(api: MockApiClient, onClose = vi.fn()) {
  const client = new QueryClient({defaultOptions: {queries: {retry: false}}});
  render(
    <QueryClientProvider client={client}>
      <ApiClientProvider client={api}>
        <NotificationProvider>
          <EhrDialog current="Epic" onClose={onClose} />
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
  return {client, onClose};
}

const switchButton = () => screen.getByRole('button', {name: 'Switch EHR'}) as HTMLButtonElement;

beforeAll(() => {
  i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
});

describe('EhrDialog', () => {
  it('lists the EHR systems with the current one chosen, and says what a switch clears', async () => {
    renderDialog(new MockApiClient());
    expect(screen.getByRole('dialog', {name: 'Change your EHR system'})).toBeTruthy();
    expect(screen.getByText(/Answers that only apply to the old EHR are cleared/)).toBeTruthy();
    expect(((await screen.findByRole('radio', {name: /Epic/})) as HTMLInputElement).checked).toBe(true);
    expect((screen.getByRole('radio', {name: /Cerner/}) as HTMLInputElement).checked).toBe(false);
  });

  it('saves only when Switch EHR is clicked, then updates the task statuses and closes', async () => {
    const user = userEvent.setup();
    const api = new MockApiClient();
    const selectVendor = vi.spyOn(api, 'selectVendor');
    const {client, onClose} = renderDialog(api);

    await user.click(await screen.findByRole('radio', {name: /Cerner/}));
    expect(selectVendor).not.toHaveBeenCalled();
    expect(onClose).not.toHaveBeenCalled();

    await user.click(switchButton());
    await vi.waitFor(() => expect(onClose).toHaveBeenCalled());
    expect(selectVendor).toHaveBeenCalledWith('Cerner');
    expect(client.getQueryData(ONBOARDING_TASKS_QUERY_KEY)).toBeTruthy();
  });

  it('saves nothing when an Epic user opens it and clicks Switch EHR', async () => {
    const user = userEvent.setup();
    const api = new MockApiClient();
    const selectVendor = vi.spyOn(api, 'selectVendor');
    const {onClose} = renderDialog(api);

    await screen.findByRole('radio', {name: /Epic/});
    expect(switchButton().disabled).toBe(true);
    await user.click(switchButton());
    expect(selectVendor).not.toHaveBeenCalled();
    expect(onClose).not.toHaveBeenCalled();
  });

  it('saves nothing when the choice goes back to the current EHR', async () => {
    const user = userEvent.setup();
    renderDialog(new MockApiClient());

    await user.click(await screen.findByRole('radio', {name: /Cerner/}));
    expect(switchButton().disabled).toBe(false);
    await user.click(screen.getByRole('radio', {name: /Epic/}));
    expect(switchButton().disabled).toBe(true);
  });

  it('moves between EHR systems with the arrow keys without saving', async () => {
    const user = userEvent.setup();
    const api = new MockApiClient();
    const selectVendor = vi.spyOn(api, 'selectVendor');
    const {onClose} = renderDialog(api);

    vi.stubGlobal('CSS', {escape: (value: string) => value});
    (await screen.findByRole('radio', {name: /Epic/})).focus();
    await user.keyboard('{ArrowRight}');
    expect((screen.getByRole('radio', {name: /Cerner/}) as HTMLInputElement).checked).toBe(true);
    expect(selectVendor).not.toHaveBeenCalled();
    expect(onClose).not.toHaveBeenCalled();
  });

  it('says the switch is saving, with the options locked, until it finishes', async () => {
    const user = userEvent.setup();
    const api = new MockApiClient();
    let finish: () => void = () => undefined;
    vi.spyOn(api, 'selectVendor').mockImplementation(() => new Promise(resolve => (finish = () => resolve([]))));
    const {onClose} = renderDialog(api);

    await user.click(await screen.findByRole('radio', {name: /Cerner/}));
    await user.click(switchButton());
    expect(screen.getByRole('status').textContent).toBe('Switching your EHR system to Cerner…');
    expect((screen.getByRole('radio', {name: /Epic/}) as HTMLInputElement).disabled).toBe(true);
    expect(switchButton().disabled).toBe(true);

    finish();
    await vi.waitFor(() => expect(onClose).toHaveBeenCalled());
  });

  it('stays open when the switch fails', async () => {
    const user = userEvent.setup();
    const api = new MockApiClient();
    vi.spyOn(api, 'selectVendor').mockRejectedValue(new Error('502'));
    const {onClose} = renderDialog(api);

    await user.click(await screen.findByRole('radio', {name: /Cerner/}));
    await user.click(switchButton());
    expect(await screen.findByText('Your EHR system couldn’t be saved. Choose it again to retry.')).toBeTruthy();
    expect(onClose).not.toHaveBeenCalled();
  });
});
