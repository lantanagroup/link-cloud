import {screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {MOCK_BAD_USERNAME} from '../../../../shell/mocks/poiTask';
import type {PoiTaskValues} from '../../../api/contracts';
import {renderPoi, useCleanPoiStorage} from './poiTestKit';

const saveBlob = vi.hoisted(() => vi.fn());

vi.mock('../../../shared/saveBlob', () => ({saveBlob}));

vi.mock('../../../routing/RouterProvider', () => ({
  useRouter: () => ({navigate: vi.fn()}),
  useLeaveGuard: vi.fn()
}));

const LOCATION: PoiTaskValues = {vendor: 'Cerner', sftpHost: 'files.example.org', sftpPort: 22, acquisitionFrequency: 'PT1H0M'};

const validateButton = () => screen.getByRole('button', {name: /^Validate Census Files/}) as HTMLButtonElement;

async function enterCredentials(user: ReturnType<typeof userEvent.setup>, username = 'svc') {
  await user.type(screen.getByRole('textbox', {name: /^SFTP username/}), username);
  await user.type(screen.getByLabelText(/^SFTP password/), 'secret');
}

const renderCerner = (values: PoiTaskValues = LOCATION, client = new MockApiClient()) => renderPoi(client, values, {}, 'InProgress', 'Cerner');

describe('PoiStep Cerner validation', () => {
  useCleanPoiStorage();

  it('holds Validate until the credentials are typed, and says why', () => {
    renderCerner();

    expect(validateButton().disabled).toBe(true);
    expect(screen.getByText('Enter the SFTP username and password to validate the files.')).toBeTruthy();
  });

  it('hides the password as it is typed', () => {
    renderCerner();

    expect((screen.getByLabelText(/^SFTP password/) as HTMLInputElement).type).toBe('password');
  });

  it('reads the files and reports how many files and patients', async () => {
    const user = userEvent.setup();
    renderCerner();
    await enterCredentials(user);

    await user.click(validateButton());

    expect(await screen.findByText('2 files read, 3 patients found.')).toBeTruthy();
    expect(screen.getByText('lantana_census_extract_20260101_080000.dat')).toBeTruthy();
    expect(screen.getByRole('button', {name: /^Validate again/})).toBeTruthy();
  });

  it('previews a file with the patient id, name and admit date', async () => {
    const user = userEvent.setup();
    renderCerner();
    await enterCredentials(user);
    await user.click(validateButton());
    await screen.findByText('2 files read, 3 patients found.');

    await user.click(screen.getAllByRole('button', {name: 'Preview'})[0]);

    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('columnheader', {name: 'FHIR Patient Id'})).toBeTruthy();
    expect(within(dialog).getByRole('columnheader', {name: 'Admit Date'})).toBeTruthy();
    expect(within(dialog).getByText('P-1001')).toBeTruthy();
    expect(within(dialog).getByText('DOE')).toBeTruthy();
    expect(within(dialog).getByText('JANE')).toBeTruthy();
  });

  it('reports a failed connection', async () => {
    const user = userEvent.setup();
    renderCerner();
    await enterCredentials(user, MOCK_BAD_USERNAME);

    await user.click(validateButton());

    expect(await screen.findByText("NHSNLink couldn't connect to the SFTP server")).toBeTruthy();
    expect(screen.queryByRole('checkbox', {name: /I acknowledge that/})).toBeNull();
  });

  it('records the acknowledgement with a hash of the username, never the username', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const review = vi.spyOn(client, 'reviewCensus');
    renderCerner(LOCATION, client);
    await enterCredentials(user);
    await user.click(validateButton());
    await screen.findByText('2 files read, 3 patients found.');

    await user.click(screen.getByRole('checkbox', {name: /I acknowledge that/}));

    expect(review).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', {name: 'Back to Home'}));

    await vi.waitFor(() => expect(review).toHaveBeenCalledTimes(1));
    const [answer, , hash] = review.mock.calls[0];
    expect(answer).toBe('Valid');
    expect(hash).toMatch(/^[0-9A-F]{64}$/);
    expect(hash).not.toContain('svc');
  });

  it('asks for a new validation once the username is edited', async () => {
    const user = userEvent.setup();
    renderCerner();
    await enterCredentials(user);
    await user.click(validateButton());
    await screen.findByText('2 files read, 3 patients found.');

    await user.type(screen.getByRole('textbox', {name: /^SFTP username/}), 'x');

    expect(screen.queryByText('2 files read, 3 patients found.')).toBeNull();
    expect(screen.queryByRole('checkbox', {name: /I acknowledge that/})).toBeNull();
  });

  it('downloads one file from the preview dialog, named for the file', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const exportFile = vi.spyOn(client, 'exportSftpFile');
    renderCerner(LOCATION, client);
    await enterCredentials(user);
    await user.click(validateButton());
    await screen.findByText('2 files read, 3 patients found.');
    await user.click(screen.getAllByRole('button', {name: 'Preview'})[0]);

    await user.click(within(await screen.findByRole('dialog')).getByRole('button', {name: 'Download this file'}));

    await vi.waitFor(() => expect(saveBlob).toHaveBeenCalledTimes(1));
    expect(exportFile).toHaveBeenCalledWith('lantana_census_extract_20260101_080000.dat', 'en-US');
    expect(saveBlob.mock.calls[0][1]).toBe('census-lantana_census_extract_20260101_080000.csv');
  });

  it('offers to download all the files once they are read', async () => {
    const user = userEvent.setup();
    renderCerner();
    await enterCredentials(user);
    await user.click(validateButton());
    await screen.findByText('2 files read, 3 patients found.');

    expect(screen.getByRole('button', {name: 'Download all files'})).toBeTruthy();
  });

  it('keeps the password out of browser storage', async () => {
    const user = userEvent.setup();
    renderCerner();
    await enterCredentials(user);
    await user.click(validateButton());
    await screen.findByText('2 files read, 3 patients found.');

    const stored = JSON.stringify({...window.sessionStorage, ...window.localStorage});
    expect(stored).not.toContain('secret');
  });
});
