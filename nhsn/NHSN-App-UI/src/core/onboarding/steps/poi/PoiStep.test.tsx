import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {CensusPullResponse, PoiTaskValues, TaskEvidence} from '../../../api/contracts';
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

function renderStep(values: PoiTaskValues = {}, client = new MockApiClient(), evidence: TaskEvidence = {}) {
  render(
    <QueryClientProvider client={new QueryClient({defaultOptions: {queries: {retry: false}}})}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <TaskFooterProvider>
            <PoiStep
              facilityId="FAC-1"
              vendor="Epic"
              task={{key: POI_TASK, status: 'InProgress', rowVersion: null, values, evidence}}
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
    window.localStorage.clear();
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

  describe('validating the census', () => {
    const pulled = (counts: Array<number | null>, failedListKey?: CensusPullResponse['failedListKey']): CensusPullResponse => ({
      rowVersion: 'v2',
      tasks: [],
      allListsFound: counts.every(count => count !== null),
      failedListKey,
      lists: CENSUS_LIST_KEYS.map((listKey, index) => ({
        listKey,
        found: counts[index] !== null,
        patientCount: counts[index] ?? undefined
      }))
    });

    const validate = (user: ReturnType<typeof userEvent.setup>, name = 'Validate Census Results') =>
      user.click(screen.getByRole('button', {name}));

    it('holds the button until every list id and the frequency are in, and says how many are missing', () => {
      renderStep();

      expect((screen.getByRole('button', {name: 'Validate Census Results'}) as HTMLButtonElement).disabled).toBe(true);
      expect(screen.getByText('Complete 7 required items to validate.')).toBeTruthy();
    });

    it('reads the lists and reports when and how many patients', async () => {
      const user = userEvent.setup();
      renderStep(COMPLETE);

      await validate(user);

      expect(await screen.findByText(/^Read \d{1,2} \w{3}, \d{2}:\d{2}$/)).toBeTruthy();
      expect(screen.getByText('138 patients across 6 of 6 lists.')).toBeTruthy();
      expect(screen.getByRole('button', {name: 'Validate Census Results again'})).toBeTruthy();
    });

    it('shows the first list with its count and one page of patients, and the other tabs', async () => {
      const user = userEvent.setup();
      renderStep(COMPLETE);

      await validate(user);

      expect(await screen.findByRole('tab', {name: 'Admit <24 h 23', selected: true})).toBeTruthy();
      expect(screen.getAllByRole('tab')).toHaveLength(CENSUS_LIST_KEYS.length);
      expect(screen.getByRole('heading', {name: FIRST_LABEL, level: 3})).toBeTruthy();
      expect(screen.getByText('FHIR List ID LIST-1 · 23 patients')).toBeTruthy();
      expect(await screen.findByRole('columnheader', {name: 'FHIR Patient ID'})).toBeTruthy();
      expect(screen.getByRole('columnheader', {name: 'Last name'})).toBeTruthy();
      expect(screen.getByRole('columnheader', {name: 'First name'})).toBeTruthy();
      expect(screen.getAllByRole('row')).toHaveLength(1 + 10);
    });

    it('moves to the next page and to another list with its own id', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      const page = vi.spyOn(client, 'getPatientListPage');
      renderStep(COMPLETE, client);
      await validate(user);
      await screen.findByRole('columnheader', {name: 'FHIR Patient ID'});

      await user.click(screen.getByRole('button', {name: 'Page 2'}));
      await waitFor(() => expect(page).toHaveBeenCalledWith('admit-lt-24', {page: 2, pageSize: 10, search: undefined}));

      await user.click(screen.getByRole('tab', {name: /^Admit 24–48 h/}));
      expect(await screen.findByText('FHIR List ID LIST-2 · 23 patients')).toBeTruthy();
      expect(page).toHaveBeenLastCalledWith('admit-24-to-48', {page: 1, pageSize: 10, search: undefined});
    });

    it('says so for a list with no patients, with no table', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      vi.spyOn(client, 'pullCensus').mockResolvedValue(pulled([0, 1, 1, 1, 1, 1]));
      vi.spyOn(client, 'getPatientListPage').mockResolvedValue({items: [], page: 1, pageSize: 10, totalCount: 0});
      renderStep(COMPLETE, client);

      await validate(user);

      expect(await screen.findByText('No patients in this list')).toBeTruthy();
      expect(screen.queryByRole('columnheader', {name: 'FHIR Patient ID'})).toBeNull();
    });

    it('says the results may have expired when the patients cannot be loaded', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      vi.spyOn(client, 'getPatientListPage').mockRejectedValue(new Error('424'));
      renderStep(COMPLETE, client);

      await validate(user);

      expect(await screen.findByText("NHSNLink couldn't load these patients")).toBeTruthy();
    });

    it('shows no results when a list was not found', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      vi.spyOn(client, 'pullCensus').mockResolvedValue(pulled([1, null, 1, 1, 1, 1], 'admit-24-to-48'));
      renderStep(COMPLETE, client);

      await validate(user);
      await screen.findByText("A list wasn't found");

      expect(screen.queryByRole('tablist')).toBeNull();
    });

    it('hides the results once an id is edited', async () => {
      const user = userEvent.setup();
      renderStep(COMPLETE);
      await validate(user);
      await screen.findByRole('tablist');

      await user.type(box(FIRST_LABEL), 'X');

      expect(await screen.findByText('Changed since last validation')).toBeTruthy();
      expect(screen.queryByRole('tablist')).toBeNull();
    });

    it('shows the results of an earlier pull the BFF still counts as current', () => {
      renderStep(COMPLETE, new MockApiClient(), {censusPull: {allListsFound: true, pulledOn: '2026-12-11T09:44:00', isCurrent: true}});

      expect(screen.getByRole('tablist', {name: 'Patient lists'})).toBeTruthy();
    });

    it('names the list that was not found and marks its box', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      vi.spyOn(client, 'pullCensus').mockResolvedValue(pulled([1, null, 1, 1, 1, 1], 'admit-24-to-48'));
      renderStep(COMPLETE, client);

      await validate(user);

      expect(await screen.findByText("A list wasn't found")).toBeTruthy();
      expect(screen.getByText(/couldn't find the Admit - Between 24 and 48 hours list/)).toBeTruthy();
      expect(screen.getByText("Not located. This List ID wasn't found in your EHR.")).toBeTruthy();
    });

    it('warns about a list that came back empty', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      vi.spyOn(client, 'pullCensus').mockResolvedValue(pulled([4, 0, 3, 3, 3, 3]));
      renderStep(COMPLETE, client);

      await validate(user);

      expect(await screen.findByText('A list returned 0 patients')).toBeTruthy();
      expect(screen.getAllByRole('listitem').map(item => item.textContent)).toContain('Admit - Between 24 and 48 hours');
    });

    it('says so when the lists could not be read at all', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      vi.spyOn(client, 'pullCensus').mockRejectedValue(new Error('down'));
      renderStep(COMPLETE, client);

      await validate(user);

      expect(await screen.findByText("NHSNLink couldn't read your lists")).toBeTruthy();
    });

    it('marks the result as changed once an id is edited, and clears the not-found mark', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      vi.spyOn(client, 'pullCensus').mockResolvedValue(pulled([1, null, 1, 1, 1, 1], 'admit-24-to-48'));
      renderStep(COMPLETE, client);
      await validate(user);
      await screen.findByText("A list wasn't found");

      await user.type(box('Admit - Between 24 and 48 hours'), 'X');

      expect(await screen.findByText('Changed since last validation')).toBeTruthy();
      expect(screen.queryByText("Not located. This List ID wasn't found in your EHR.")).toBeNull();
    });

    it('shows an earlier pull the BFF still counts as current', () => {
      renderStep(COMPLETE, new MockApiClient(), {censusPull: {allListsFound: true, pulledOn: '2026-12-11T09:44:00', isCurrent: true}});

      expect(screen.getByText('Read 11 Dec, 09:44')).toBeTruthy();
      expect(screen.getByText('All 6 lists were located.')).toBeTruthy();
    });

    it('shows an earlier pull the BFF calls out of date as changed since last validation', () => {
      renderStep(COMPLETE, new MockApiClient(), {censusPull: {allListsFound: true, pulledOn: '2026-12-11T09:44:00', isCurrent: false}});

      expect(screen.getByText('Changed since last validation')).toBeTruthy();
      expect(screen.queryByText('All 6 lists were located.')).toBeNull();
    });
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
