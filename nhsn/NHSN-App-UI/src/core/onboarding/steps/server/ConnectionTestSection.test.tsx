import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {FHIR_ERRORS_FILE} from '../../../shared/appConstants';
import {ConnectionTestSection} from './ConnectionTestSection';
import {INVALID_BASE_URL_MESSAGE_KEY} from './constants';
import type {ConnectionOutcome} from './types';

const stub = vi.hoisted(() => ({saveBlob: vi.fn()}));

vi.mock('../../../shared/saveBlob', () => ({saveBlob: stub.saveBlob}));

const URL = 'https://ehr.example.org/fhir';
const DETAIL = `Unable to connect to the provided FHIR server URL.\nerrorMessage: Unable to connect to the FHIR server at ${URL}/metadata: the host name could not be found. Check the URL for a typo.`;

const FAILED: ConnectionOutcome = {
  valuesKey: 'k',
  url: URL,
  testedOn: '2026-12-18T09:00:00Z',
  success: false,
  messageKey: 'fhirServerInfo.messages.testFailure',
  detail: DETAIL
};

function renderSection(outcome: ConnectionOutcome) {
  render(
    <ConnectionTestSection
      outcome={outcome}
      recheck={null}
      tested
      testing={false}
      cancelled={false}
      cancelledTooLate={false}
      canTest
      onTest={vi.fn()}
      onCancel={vi.fn()}
    />
  );
}

describe('ConnectionTestSection', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  beforeEach(() => {
    stub.saveBlob.mockClear();
  });

  it('shows the server message from Link under the failed test', () => {
    renderSection(FAILED);

    expect(screen.getByText('Connection Unsuccessful')).toBeTruthy();
    expect(screen.getByText('Server message:')).toBeTruthy();
    expect(screen.getByText(/the host name could not be found/)).toBeTruthy();
  });

  it('downloads the error messages with the base URL and the server message', async () => {
    const user = userEvent.setup();
    renderSection(FAILED);

    await user.click(screen.getByRole('button', {name: 'Download Error Messages'}));

    expect(stub.saveBlob).toHaveBeenCalledTimes(1);
    const [blob, fileName] = stub.saveBlob.mock.calls[0] as [Blob, string];
    expect(fileName).toBe(FHIR_ERRORS_FILE);
    const text = await blob.text();
    expect(text).toContain(`FHIR Server Base URL: ${URL}`);
    expect(text).toContain(`Details: ${DETAIL}`);
  });

  it('offers the download without a server message, and says none was returned', async () => {
    const user = userEvent.setup();
    renderSection({...FAILED, detail: undefined});

    expect(screen.queryByText('Server message:')).toBeNull();
    await user.click(screen.getByRole('button', {name: 'Download Error Messages'}));

    const [blob] = stub.saveBlob.mock.calls[0] as [Blob, string];
    expect(await blob.text()).toContain('Details: none returned by the server');
  });

  it('keeps the invalid URL message without a download', () => {
    renderSection({...FAILED, messageKey: INVALID_BASE_URL_MESSAGE_KEY, detail: undefined});

    expect(screen.getByText('NHSNLink couldn’t use this base URL. Check it with IT and try again.')).toBeTruthy();
    expect(screen.queryByRole('button', {name: 'Download Error Messages'})).toBeNull();
  });

  it('says the test could not be run, without a server message or download, when the request failed', () => {
    renderSection({...FAILED, requestFailed: true});

    expect(screen.getByText('The connection test couldn’t be run. Try again.')).toBeTruthy();
    expect(screen.queryByText('Server message:')).toBeNull();
    expect(screen.queryByRole('button', {name: 'Download Error Messages'})).toBeNull();
  });
});
