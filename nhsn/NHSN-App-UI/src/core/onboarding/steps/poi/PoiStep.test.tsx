import {screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeEach, describe, expect, it, vi} from 'vitest';
import {ROUTE_ID} from '../../../routing/constants';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import type {PoiTaskValues, TaskEvidence} from '../../../api/contracts';
import {POI_TASK} from './constants';
import {box, COMPLETE, FIRST_LABEL, renderPoi, spin, useCleanPoiStorage} from './poiTestKit';

const renderStep = (values: PoiTaskValues = {}, client = new MockApiClient(), evidence: TaskEvidence = {}) => renderPoi(client, values, evidence);

const stub = vi.hoisted(() => ({navigate: vi.fn(), leaveGuard: vi.fn()}));

vi.mock('../../../routing/RouterProvider', () => ({
  useRouter: () => ({navigate: stub.navigate}),
  useLeaveGuard: stub.leaveGuard
}));

describe('PoiStep', () => {
  useCleanPoiStorage();

  beforeEach(() => {
    stub.navigate.mockClear();
  });

  it('names the EHR and shows one labelled box per list, grouped as Admit and Discharge', () => {
    renderStep();

    expect(screen.getByRole('heading', {name: 'Epic patient lists'})).toBeTruthy();
    expect(screen.getByRole('group', {name: /Admit lists/})).toBeTruthy();
    expect(screen.getByRole('group', {name: /Discharge lists/})).toBeTruthy();
    expect(screen.getAllByRole('textbox')).toHaveLength(CENSUS_LIST_KEYS.length);
  });

  it('spells out the allowed frequency range in the hint', () => {
    renderStep();

    expect(screen.getByText('How often NHSNLink reads your lists. Between 5 minutes and 24 hours.')).toBeTruthy();
  });

  it('says the current frequency in the hint once one is set', () => {
    renderStep({acquisitionFrequency: 'PT1H30M'});

    expect(screen.getByText(/Currently every 1 h 30 min\./)).toBeTruthy();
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

  it('goes on to an unfinished Step 2 task instead of the dashboard', async () => {
    const user = userEvent.setup();
    renderPoi(new MockApiClient(), COMPLETE, {}, 'InProgress', 'Epic', ['Facility', 'Server', 'Hsloc']);

    await user.click(screen.getByRole('button', {name: 'Next unfinished: Map Encounter Codes'}));

    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.ENCOUNTER}}));
  });

  it('lets the user leave while a bad value is shown', async () => {
    const user = userEvent.setup();
    renderStep(COMPLETE);
    await user.clear(spin('Minutes'));
    await user.type(spin('Minutes'), '75');

    await user.click(screen.getByRole('button', {name: 'Back to Home'}));

    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.DASHBOARD}}));
  });

  it('returns to the dashboard with required values still empty', async () => {
    const user = userEvent.setup();
    renderStep();

    await user.click(screen.getByRole('button', {name: 'Back to Home'}));

    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.DASHBOARD}}));
  });
});
