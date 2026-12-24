import {screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import type {CensusPullResponse, PoiTaskValues, TaskEvidence} from '../../../api/contracts';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {box, COMPLETE, FIRST_LABEL, renderPoi, useCleanPoiStorage} from './poiTestKit';

const renderStep = (values: PoiTaskValues = {}, client = new MockApiClient(), evidence: TaskEvidence = {}) => renderPoi(client, values, evidence);

const stub = vi.hoisted(() => ({navigate: vi.fn(), leaveGuard: vi.fn(), saveBlob: vi.fn()}));

vi.mock('../../../shared/saveBlob', () => ({saveBlob: stub.saveBlob}));

vi.mock('../../../routing/RouterProvider', () => ({
  useRouter: () => ({navigate: stub.navigate}),
  useLeaveGuard: stub.leaveGuard
}));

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

describe('PoiStep census', () => {
  useCleanPoiStorage();

  beforeEach(() => stub.saveBlob.mockClear());

  describe('validating the census', () => {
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
      await waitFor(() => expect(page).toHaveBeenCalledWith('admit-lt-24', expect.objectContaining({page: 2, pageSize: 10})));

      await user.click(screen.getByRole('tab', {name: /^Admit 24–48 h/}));
      expect(await screen.findByText('FHIR List ID LIST-2 · 23 patients')).toBeTruthy();
      expect(page).toHaveBeenLastCalledWith('admit-24-to-48', expect.objectContaining({page: 1, pageSize: 10}));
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
  describe('browsing the results', () => {
    const open = async (client = new MockApiClient()) => {
      const user = userEvent.setup();
      renderStep(COMPLETE, client);
      await user.click(screen.getByRole('button', {name: 'Validate Census Results'}));
      await screen.findByRole('columnheader', {name: /FHIR Patient ID/});
      return {user, client};
    };

    it('asks for the patients that match the filter and says when none do', async () => {
      const {user, client} = await open();
      const page = vi.spyOn(client, 'getPatientListPage');

      await user.type(screen.getByRole('textbox', {name: 'Filter patients in this list'}), 'zzz');

      expect(await screen.findByText('No patients match this filter.')).toBeTruthy();
      expect(page).toHaveBeenLastCalledWith('admit-lt-24', expect.objectContaining({search: 'zzz', page: 1}));
      expect(screen.getByRole('columnheader', {name: /Last name/})).toBeTruthy();
    });

    it('sorts by a column, and the other way on a second click', async () => {
      const {user, client} = await open();
      const page = vi.spyOn(client, 'getPatientListPage');

      await user.click(screen.getByRole('button', {name: /Last name/}));
      await waitFor(() => expect(page).toHaveBeenLastCalledWith('admit-lt-24', expect.objectContaining({sortBy: 'LastName', descending: false})), {timeout: 4000});

      await user.click(screen.getByRole('button', {name: /Last name/}));
      await waitFor(() => expect(page).toHaveBeenLastCalledWith('admit-lt-24', expect.objectContaining({sortBy: 'LastName', descending: true})), {timeout: 4000});
    });

    it('starts each list unfiltered and sorted by patient id', async () => {
      const {user} = await open();
      await user.type(screen.getByRole('textbox', {name: 'Filter patients in this list'}), 'abc');

      await user.click(screen.getByRole('tab', {name: /^Admit 24–48 h/}));

      expect((screen.getByRole('textbox', {name: 'Filter patients in this list'}) as HTMLInputElement).value).toBe('');
    });

    it('saves one list as a csv named for it', async () => {
      const {user, client} = await open();
      const blob = new Blob(['id']);
      const exportList = vi.spyOn(client, 'exportPatientList').mockResolvedValue(blob);

      await user.click(screen.getByRole('button', {name: 'Download this list'}));

      await waitFor(() => expect(stub.saveBlob).toHaveBeenCalledWith(blob, 'census-admit-lt-24.csv'));
      expect(exportList).toHaveBeenCalledWith('admit-lt-24');
    });

    it('saves all the lists as one zip', async () => {
      const {user, client} = await open();
      const blob = new Blob(['zip']);
      vi.spyOn(client, 'exportAllPatientLists').mockResolvedValue(blob);

      await user.click(screen.getByRole('button', {name: 'Download all results'}));

      await waitFor(() => expect(stub.saveBlob).toHaveBeenCalledWith(blob, 'census-results-all-lists.zip'));
    });

    it('says so, and saves nothing, when a download fails', async () => {
      const {user, client} = await open();
      vi.spyOn(client, 'exportPatientList').mockRejectedValue(new Error('424'));

      await user.click(screen.getByRole('button', {name: 'Download this list'}));

      expect(await screen.findByText("NHSNLink couldn't download the results. Try again.")).toBeTruthy();
      expect(stub.saveBlob).not.toHaveBeenCalled();
    });

    it('offers no download before the lists are validated', () => {
      renderStep(COMPLETE);

      expect(screen.queryByRole('button', {name: 'Download all results'})).toBeNull();
    });
  });
  describe('confirming the results', () => {
    const PULL = {allListsFound: true, pulledOn: '2026-12-11T09:44:00', isCurrent: true};
    const radio = (name: string) => screen.getByRole('radio', {name: new RegExp(name)}) as HTMLInputElement;

    const validated = async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      renderStep(COMPLETE, client);
      await user.click(screen.getByRole('button', {name: 'Validate Census Results'}));
      await screen.findByRole('tablist');
      return {user, client};
    };

    it('asks nothing until the lists have been validated', () => {
      renderStep(COMPLETE);

      expect(screen.queryByRole('radio')).toBeNull();
    });

    it('holds the question back, and says why, when a list was not found', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      vi.spyOn(client, 'pullCensus').mockResolvedValue(pulled([1, null, 1, 1, 1, 1], 'admit-24-to-48'));
      renderStep(COMPLETE, client);

      await user.click(screen.getByRole('button', {name: 'Validate Census Results'}));

      expect(await screen.findByText('Available once every list is located.')).toBeTruthy();
      expect(radio('Yes, results are valid').disabled).toBe(true);
    });

    it('saves "valid", confirms it and offers Complete in the footer', async () => {
      const {user, client} = await validated();
      const review = vi.spyOn(client, 'reviewCensus');

      await user.click(radio('Yes, results are valid'));

      await waitFor(() => expect(review).toHaveBeenCalledWith('Valid', expect.anything()));
      expect(await screen.findAllByText('Census results confirmed valid.')).not.toHaveLength(0);
      expect(screen.getAllByText('Complete').length).toBeGreaterThan(1);
    });

    it('saves "does not match" and lists the possible reasons', async () => {
      const {user, client} = await validated();
      const review = vi.spyOn(client, 'reviewCensus');

      await user.click(radio("No, results don't match"));

      await waitFor(() => expect(review).toHaveBeenCalledWith('DoesNotMatch', expect.anything()));
      expect(await screen.findByText("The results don't match your EHR")).toBeTruthy();
      expect(screen.getByText('The FHIR Server URL is not configured correctly.')).toBeTruthy();
      expect(screen.queryByText('Complete')).toBeNull();
    });

    it('says so when the answer could not be saved', async () => {
      const {user, client} = await validated();
      vi.spyOn(client, 'reviewCensus').mockRejectedValue(new Error('down'));

      await user.click(radio('Yes, results are valid'));

      expect(await screen.findByText("NHSNLink couldn't save your answer. Try again.")).toBeTruthy();
    });

    it('forgets the answer when the lists are validated again', async () => {
      const {user} = await validated();
      await user.click(radio('Yes, results are valid'));
      await screen.findAllByText('Census results confirmed valid.');

      await user.click(screen.getByRole('button', {name: 'Validate Census Results again'}));

      await waitFor(() => expect(radio('Yes, results are valid').checked).toBe(false));
    });

    it('shows the saved answer after a reload while it is current', () => {
      renderStep(COMPLETE, new MockApiClient(), {censusPull: PULL, censusReview: {answer: 'Valid', reviewedOn: PULL.pulledOn, isCurrent: true}});

      expect(radio('Yes, results are valid').checked).toBe(true);
    });

    it('does not show a saved answer the BFF calls out of date', () => {
      renderStep(COMPLETE, new MockApiClient(), {censusPull: PULL, censusReview: {answer: 'Valid', reviewedOn: PULL.pulledOn, isCurrent: false}});

      expect(radio('Yes, results are valid').checked).toBe(false);
    });

    it('tells the user they are editing a completed task, and undoes the edit', async () => {
      const user = userEvent.setup();
      renderPoi(new MockApiClient(), COMPLETE, {censusPull: PULL, censusReview: {answer: 'Valid', reviewedOn: PULL.pulledOn, isCurrent: true}}, 'Complete');
      
      await user.type(box(FIRST_LABEL), 'X');

      expect(await screen.findByText('You’re editing a completed task')).toBeTruthy();
      expect(screen.getByText('Validate the census')).toBeTruthy();

      await user.click(screen.getByRole('button', {name: 'Undo my changes'}));

      expect(box(FIRST_LABEL).value).toBe('LIST-1');
      await waitFor(() => expect(screen.queryByText('You’re editing a completed task')).toBeNull());
    });
  });
});
