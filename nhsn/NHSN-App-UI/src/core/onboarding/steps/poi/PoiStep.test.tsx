import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {PoiTaskValues} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {ROUTE_ID} from '../../../routing/constants';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {TaskFooterHost, TaskFooterProvider} from '../../TaskFooterHost';
import {POI_TASK} from './constants';
import {PoiStep} from './PoiStep';

const stub = vi.hoisted(() => ({navigate: vi.fn(), leaveGuard: vi.fn()}));

vi.mock('../../../routing/RouterProvider', () => ({
  useRouter: () => ({navigate: stub.navigate}),
  useLeaveGuard: stub.leaveGuard
}));

const FIRST_LABEL = 'Admit - Within 24 Hours';

const COMPLETE: PoiTaskValues = {
  patientListIds: Object.fromEntries(CENSUS_LIST_KEYS.map((key, index) => [key, `LIST-${index + 1}`])),
  acquisitionFrequency: 'PT1H0M'
};

function renderStep(values: PoiTaskValues = {}, client = new MockApiClient()) {
  render(
    <QueryClientProvider client={new QueryClient({defaultOptions: {queries: {retry: false}}})}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <TaskFooterProvider>
            <PoiStep
              facilityId="FAC-1"
              vendor="Epic"
              task={{key: POI_TASK, status: 'InProgress', rowVersion: null, values, evidence: {}}}
              onSaved={vi.fn()}
            />
            <TaskFooterHost />
          </TaskFooterProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
  return client;
}

const spin = (name: string) => screen.getByRole('spinbutton', {name: new RegExp(`^${name}`)}) as HTMLInputElement;

const box = (name: string) => screen.getByRole('textbox', {name: new RegExp(`^${name}`)}) as HTMLInputElement;

describe('PoiStep', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  beforeEach(() => {
    stub.navigate.mockClear();
    window.sessionStorage.clear();
  });

  it('names the EHR and shows one labelled box per list, grouped as Admit and Discharge', () => {
    renderStep();

    expect(screen.getByRole('heading', {name: 'Epic patient lists'})).toBeTruthy();
    expect(screen.getByRole('group', {name: /Admit lists/})).toBeTruthy();
    expect(screen.getByRole('group', {name: /Discharge lists/})).toBeTruthy();
    expect(screen.getAllByRole('textbox')).toHaveLength(CENSUS_LIST_KEYS.length);
  });

  it('shows the saved list ids in their own boxes', () => {
    renderStep(COMPLETE);

    expect(box(FIRST_LABEL).value).toBe('LIST-1');
    expect(box('Discharge - Where lookback of admission is over 48 hours').value).toBe('LIST-6');
  });

  it('asks for a blank list id once the user has left the box', async () => {
    const user = userEvent.setup();
    renderStep();

    await user.click(box(FIRST_LABEL));
    await user.tab();

    expect(await screen.findByText('Enter the FHIR List ID.')).toBeTruthy();
  });

  it('refuses an id with characters a FHIR id cannot have', async () => {
    const user = userEvent.setup();
    renderStep();

    await user.type(box(FIRST_LABEL), 'bad id!');
    await user.tab();

    expect(await screen.findByText('Use only letters, numbers, hyphens and periods.')).toBeTruthy();
  });

  it('flags a list id that is already used for another list', async () => {
    const user = userEvent.setup();
    renderStep({patientListIds: {'admit-lt-24': 'SAME'}});

    await user.type(box('Admit - Between 24 and 48 hours'), 'same');
    await user.tab();

    expect(await screen.findByText('This List ID is already used for another list.')).toBeTruthy();
  });

  it('saves a valid id without waiting for the other lists', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const save = vi.spyOn(client, 'saveOnboardingTask');
    renderStep({}, client);

    await user.type(box(FIRST_LABEL), 'LIST-1');

    await waitFor(
      () => expect(save).toHaveBeenCalledWith(POI_TASK, {patientListIds: {'admit-lt-24': 'LIST-1'}}, null, expect.anything()),
      {timeout: 5000}
    );
  });

  it('does not save an id with a format error', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const save = vi.spyOn(client, 'saveOnboardingTask');
    renderStep({}, client);

    await user.type(box(FIRST_LABEL), 'bad id!');
    await user.tab();
    await screen.findByText('Use only letters, numbers, hyphens and periods.');

    expect(save).not.toHaveBeenCalled();
  });

  it('shows the saved frequency as hours and minutes', () => {
    renderStep({acquisitionFrequency: 'PT1H30M'});

    expect(spin('Hours').value).toBe('1');
    expect(spin('Minutes').value).toBe('30');
  });

  it('leaves both boxes empty while no frequency is set, and asks for one once the user has left them', async () => {
    const user = userEvent.setup();
    renderStep();

    expect(spin('Hours').value).toBe('');
    await user.click(spin('Hours'));
    await user.tab();

    expect(await screen.findByText('Enter how often NHSNLink should read your lists.')).toBeTruthy();
  });

  it('saves the frequency as soon as hours are entered, with minutes at zero', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const save = vi.spyOn(client, 'saveOnboardingTask');
    renderStep({}, client);

    await user.type(spin('Hours'), '2');

    await waitFor(() => expect(save).toHaveBeenCalledWith(POI_TASK, {acquisitionFrequency: 'PT2H0M'}, null, expect.anything()), {
      timeout: 5000
    });
  });

  it('refuses minutes above 59 without saving them', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const save = vi.spyOn(client, 'saveOnboardingTask');
    renderStep({acquisitionFrequency: 'PT1H0M'}, client);

    await user.clear(spin('Minutes'));
    await user.type(spin('Minutes'), '75');
    await user.tab();

    expect(await screen.findByText('Minutes must be between 0 and 59.')).toBeTruthy();
    expect(save).not.toHaveBeenCalled();
  });

  it('refuses a total over 24 hours', async () => {
    const user = userEvent.setup();
    renderStep({acquisitionFrequency: 'PT24H0M'});

    await user.clear(spin('Minutes'));
    await user.type(spin('Minutes'), '30');
    await user.tab();

    expect(await screen.findByText('Use between 5 minutes and 24 hours in total.')).toBeTruthy();
  });

  it('goes back to Map Encounter Codes', async () => {
    const user = userEvent.setup();
    renderStep(COMPLETE);

    await user.click(screen.getByRole('button', {name: 'Previous'}));

    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.ENCOUNTER}}));
  });

  it('returns to the dashboard when nothing is left to fix', async () => {
    const user = userEvent.setup();
    renderStep(COMPLETE);

    await user.click(screen.getByRole('button', {name: 'Back to Home'}));

    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.DASHBOARD}}));
  });

  it('stays and shows every problem when the user tries to go on with ids missing', async () => {
    const user = userEvent.setup();
    renderStep();

    await user.click(screen.getByRole('button', {name: 'Back to Home'}));

    expect((await screen.findAllByText('Enter the FHIR List ID.')).length).toBe(CENSUS_LIST_KEYS.length);
    expect(stub.navigate).not.toHaveBeenCalled();
  });
});
