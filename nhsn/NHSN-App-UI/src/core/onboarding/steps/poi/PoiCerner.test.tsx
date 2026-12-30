import {screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import type {PoiTaskValues} from '../../../api/contracts';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {saveBlob} from '../../../shared/saveBlob';
import {CERNER_INSTRUCTIONS_FILE} from './constants';
import {box, renderPoi, useCleanPoiStorage} from './poiTestKit';

vi.mock('../../../routing/RouterProvider', () => ({
  useRouter: () => ({navigate: vi.fn()}),
  useLeaveGuard: vi.fn()
}));

vi.mock('../../../shared/saveBlob', () => ({saveBlob: vi.fn()}));

const CERNER: PoiTaskValues = {vendor: 'Cerner'};

const renderCerner = (values: PoiTaskValues = CERNER, client = new MockApiClient()) =>
  renderPoi(client, values, {}, 'InProgress', 'Cerner');

describe('PoiStep for a Cerner facility', () => {
  useCleanPoiStorage();

  it('shows the SFTP location fields and none of the Epic list boxes or census pull', () => {
    renderCerner();

    expect(screen.getByRole('heading', {name: 'Census files (SFTP)'})).toBeTruthy();
    expect(box('SFTP Host URL')).toBeTruthy();
    expect(box('SFTP port')).toBeTruthy();
    expect(box('Remote directory')).toBeTruthy();
    expect(screen.queryByRole('group', {name: /Admit lists/})).toBeNull();
    expect(screen.queryByRole('button', {name: /Validate Census Results/})).toBeNull();
    expect(screen.getByText(/How often NHSNLink reads your census files/)).toBeTruthy();
  });

  it('starts with remove-files ticked, as the BFF assumes', () => {
    renderCerner();

    expect((screen.getByRole('checkbox', {name: /Remove files after processing/}) as HTMLInputElement).checked).toBe(true);
  });

  it('shows the saved location', () => {
    renderCerner({vendor: 'Cerner', sftpHost: 'files.example.org', sftpPort: 2222, sftpRemoteDirectory: '/census', removeFilesAfterProcessing: false});

    expect(box('SFTP Host URL').value).toBe('files.example.org');
    expect(box('SFTP port').value).toBe('2222');
    expect(box('Remote directory').value).toBe('/census');
    expect((screen.getByRole('checkbox', {name: /Remove files after processing/}) as HTMLInputElement).checked).toBe(false);
  });

  it('asks for the host once the user has left the box', async () => {
    const user = userEvent.setup();
    renderCerner();

    await user.click(box('SFTP Host URL'));
    await user.tab();

    expect(await screen.findByText('Enter the SFTP host.')).toBeTruthy();
  });

  it('refuses a host written as a URL', async () => {
    const user = userEvent.setup();
    renderCerner();

    await user.type(box('SFTP Host URL'), 'sftp://files.example.org');
    await user.tab();

    expect(await screen.findByText(/Use a server address such as/)).toBeTruthy();
  });

  it('refuses a host with a port on the end', async () => {
    const user = userEvent.setup();
    renderCerner();

    await user.type(box('SFTP Host URL'), 'files.example.org:22');
    await user.tab();

    expect(await screen.findByText(/Use a server address such as/)).toBeTruthy();
  });

  it('refuses a port that is not a whole number, and one out of range', async () => {
    const user = userEvent.setup();
    renderCerner();

    await user.type(box('SFTP port'), '22a');
    await user.tab();
    expect(await screen.findByText('Enter the port as a whole number.')).toBeTruthy();

    await user.clear(box('SFTP port'));
    await user.type(box('SFTP port'), '70000');
    await user.tab();
    expect(await screen.findByText('Enter a port from 1 to 65535. SFTP usually uses 22.')).toBeTruthy();
  });

  it('refuses a directory that does not start with a slash', async () => {
    const user = userEvent.setup();
    renderCerner();

    await user.type(box('Remote directory'), 'census');
    await user.tab();

    expect(await screen.findByText(/Start the path with \//)).toBeTruthy();
  });

  it('downloads the Cerner instructions', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const download = vi.spyOn(client, 'getCensusInstructionsPdf');
    renderCerner(CERNER, client);

    await user.click(screen.getByRole('button', {name: /Download PDF instructions/}));

    await waitFor(() => expect(saveBlob).toHaveBeenCalledWith(expect.anything(), CERNER_INSTRUCTIONS_FILE));
    expect(download).toHaveBeenCalledWith('Cerner');
  });
});
