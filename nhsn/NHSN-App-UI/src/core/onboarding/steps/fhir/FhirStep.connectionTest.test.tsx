import React from 'react';
import {render, screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeEach, describe, expect, it} from 'vitest';
import {AppRoot} from '../../../AppRoot';
import type {ConnectionResult} from '../../../api/contracts';
import {ensureI18nInitialized} from '../../../localization/i18n';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {createEmptyDraft, STEP_IDS} from '../../types';

/**
 * The FHIR step's Test Connection result, rendered. The mock client never fails a well-formed
 * URL, so the failure the server would give is injected here - this is the only place a failed
 * probe's detail is seen on screen.
 *
 * Imports from `shell` for the same reason walking-skeleton.test.tsx does: a test file is on
 * neither entry point's import graph.
 */
class ProbeClient extends MockApiClient {
  constructor(private readonly probe: ConnectionResult) {
    super();
  }

  override async testFhirConnection(): Promise<ConnectionResult> {
    return this.probe;
  }
}

const DETAIL = 'Unable to connect to the provided FHIR server URL.\nerrorMessage: No such host is known.';

describe('FHIR step connection test', () => {
  beforeEach(async () => {
    await ensureI18nInitialized();
    window.localStorage.clear();
    // A draft that has legitimately reached the FHIR step; under-filled, the deep link drops back.
    window.localStorage.setItem(
      'nhsn-app-ui.mockDraft.MOCK-FACILITY-001',
      JSON.stringify({
        ...createEmptyDraft(),
        currentStepId: 'fhir',
        unlockedStepIds: STEP_IDS.slice(0, STEP_IDS.indexOf('fhir') + 1),
        facilityInfo: {vendor: 'Epic', timeZone: 'America/New_York'}
      })
    );
    window.history.pushState({}, '', '/onboarding/fhir');
  });

  async function testConnection(probe: ConnectionResult) {
    const user = userEvent.setup();
    const {container} = render(<AppRoot client={new ProbeClient(probe)} baseUrl="/" />);

    await user.type(
      await screen.findByRole('textbox', {name: /FHIR Server Base URL/}),
      'https://ehr.example.org/fhir/r4'
    );
    await user.click(screen.getByRole('button', {name: 'Test Connection'}));

    await waitFor(() => expect(container.querySelector('.fhir-test-result .result-icon')).not.toBeNull());
    return container.querySelector('.fhir-test-result') as HTMLElement;
  }

  it('shows why a failed test failed', async () => {
    const result = await testConnection({
      success: false,
      messageKey: 'fhirServerInfo.messages.testFailure',
      detail: DETAIL
    });

    expect(result.getAttribute('role')).toBe('status');
    expect(result.textContent).toContain('Connection test failed.');
    expect(result.querySelector('.result-detail')?.textContent).toBe(DETAIL);
  });

  it('shows no detail line when the server gave no reason', async () => {
    const result = await testConnection({success: false, messageKey: 'fhirServerInfo.messages.testFailure'});

    expect(result.textContent).toContain('Connection test failed.');
    expect(result.querySelector('.result-detail')).toBeNull();
  });

  it('shows a success without a detail line', async () => {
    const result = await testConnection({success: true, messageKey: 'fhirServerInfo.messages.testSuccess'});

    expect(result.textContent).toContain('Connection test succeeded.');
    expect(result.querySelector('.result-detail')).toBeNull();
  });
});
