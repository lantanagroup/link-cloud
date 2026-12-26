import {screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import type {PoiTaskValues, TaskEvidence} from '../../../api/contracts';
import {box, COMPLETE, FIRST_LABEL, pulled, renderPoi, useCleanPoiStorage} from './poiTestKit';

const renderStep = (values: PoiTaskValues = {}, client = new MockApiClient(), evidence: TaskEvidence = {}) => renderPoi(client, values, evidence);

const stub = vi.hoisted(() => ({navigate: vi.fn(), leaveGuard: vi.fn(), saveBlob: vi.fn()}));

vi.mock('../../../shared/saveBlob', () => ({saveBlob: stub.saveBlob}));

vi.mock('../../../routing/RouterProvider', () => ({
  useRouter: () => ({navigate: stub.navigate}),
  useLeaveGuard: stub.leaveGuard
}));

describe('PoiStep census results', () => {
  useCleanPoiStorage();

  beforeEach(() => stub.saveBlob.mockClear());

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
      expect(exportList).toHaveBeenCalledWith('admit-lt-24', 'en-US');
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
      expect(screen.getByText('Complete')).toBeTruthy();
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
