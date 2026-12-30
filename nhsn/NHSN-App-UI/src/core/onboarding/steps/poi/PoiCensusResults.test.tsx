import {act, screen, waitFor} from '@testing-library/react';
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
      await screen.findByRole('columnheader', {name: /FHIR Patient ID/}, {timeout: 4000});
      return {user, client};
    };

    it('asks for the patients that match the filter and says when none do', async () => {
      const {user, client} = await open();
      const page = vi.spyOn(client, 'getPatientListPage');

      await user.type(screen.getByRole('searchbox', {name: 'Filter patients in this list'}), 'zzz');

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
      await user.type(screen.getByRole('searchbox', {name: 'Filter patients in this list'}), 'abc');

      await user.click(screen.getByRole('tab', {name: /^Admit 24–48 h/}));

      expect((screen.getByRole('searchbox', {name: 'Filter patients in this list'}) as HTMLInputElement).value).toBe('');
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
    const acknowledgement = () => screen.getByRole('checkbox', {name: /I acknowledge that the census results are accurate/}) as HTMLInputElement;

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

      expect(screen.queryByRole('checkbox', {name: /I acknowledge/})).toBeNull();
    });

    it('holds the question back, and says why, when a list was not found', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      vi.spyOn(client, 'pullCensus').mockResolvedValue(pulled([1, null, 1, 1, 1, 1], 'admit-24-to-48'));
      renderStep(COMPLETE, client);

      await user.click(screen.getByRole('button', {name: 'Validate Census Results'}));

      expect(await screen.findByText('Available once every list is located.')).toBeTruthy();
      expect(acknowledgement().disabled).toBe(true);
    });

    const leaveScreen = () => stub.leaveGuard.mock.lastCall![0]() as Promise<boolean>;

    it('saves "valid" as soon as the box is ticked', async () => {
      const {user, client} = await validated();
      const review = vi.spyOn(client, 'reviewCensus');

      await user.click(acknowledgement());

      await waitFor(() => expect(review).toHaveBeenCalledExactlyOnceWith('Valid', expect.anything(), undefined));
      expect(await screen.findAllByText('Census results confirmed accurate.')).not.toHaveLength(0);
      expect(await screen.findByText('Complete')).toBeTruthy();
    });

    it('saves "does not match" as soon as the box is cleared', async () => {
      const {user, client} = await validated();
      const review = vi.spyOn(client, 'reviewCensus');
      await user.click(acknowledgement());
      await screen.findByText('Complete');

      await user.click(acknowledgement());

      await waitFor(() => expect(review).toHaveBeenLastCalledWith('DoesNotMatch', expect.anything(), undefined));
      await waitFor(() => expect(screen.queryByText('Complete')).toBeNull());
    });

    it('clears the box and says so when the answer could not be saved', async () => {
      const {user, client} = await validated();
      vi.spyOn(client, 'reviewCensus').mockRejectedValue(new Error('down'));

      await user.click(acknowledgement());

      expect(await screen.findByText("NHSNLink couldn't save your answer. Try again.")).toBeTruthy();
      expect(acknowledgement().checked).toBe(false);
      expect(screen.queryByText('Complete')).toBeNull();
      expect(await leaveScreen()).toBe(true);
    });

    it('keeps the last of two quick answers, and waits for it before leaving', async () => {
      const {user, client} = await validated();
      const send = client.reviewCensus.bind(client);
      let release = () => {};
      const held = new Promise<void>(resolve => (release = resolve));
      const review = vi.spyOn(client, 'reviewCensus').mockImplementation(async (...args) => {
        await held;
        return send(...args);
      });
      await user.click(acknowledgement());
      await user.click(acknowledgement());
      let left: boolean | undefined;
      const leaving = leaveScreen().then(result => (left = result as boolean));
      expect(left).toBeUndefined();

      await act(async () => {
        release();
        await leaving;
      });

      expect(left).toBe(true);
      expect(review.mock.calls.map(call => call[0])).toEqual(['Valid', 'DoesNotMatch']);
      expect(acknowledgement().checked).toBe(false);
    });

    it('forgets the answer when the lists are validated again', async () => {
      const {user} = await validated();
      await user.click(acknowledgement());
      await screen.findAllByText('Census results confirmed accurate.');

      await user.click(screen.getByRole('button', {name: 'Validate Census Results again'}));

      await waitFor(() => expect(acknowledgement().checked).toBe(false));
    });

    it('shows the saved answer after a reload while it is current', () => {
      renderStep(COMPLETE, new MockApiClient(), {censusPull: PULL, censusReview: {answer: 'Valid', reviewedOn: PULL.pulledOn, isCurrent: true}});

      expect(acknowledgement().checked).toBe(true);
    });

    it('does not show a saved answer the BFF calls out of date', () => {
      renderStep(COMPLETE, new MockApiClient(), {censusPull: PULL, censusReview: {answer: 'Valid', reviewedOn: PULL.pulledOn, isCurrent: false}});

      expect(acknowledgement().checked).toBe(false);
    });

    it('tells the user they are editing a completed task, and undoes the edit', async () => {
      const user = userEvent.setup();
      renderPoi(new MockApiClient(), COMPLETE, {censusPull: PULL, censusReview: {answer: 'Valid', reviewedOn: PULL.pulledOn, isCurrent: true}}, 'Complete');
      
      await user.type(box(FIRST_LABEL), 'X');

      expect(await screen.findByText('You’re editing a completed task')).toBeTruthy();
      expect(screen.getByText('Validate the census')).toBeTruthy();

      await user.click(screen.getByRole('button', {name: 'Undo my changes'}));

      expect(box(FIRST_LABEL).value).toBe('LIST-1');
      expect(document.activeElement).toBe(box(FIRST_LABEL));
      await waitFor(() => expect(screen.queryByText('You’re editing a completed task')).toBeNull());
    });
  });
});
