import React from 'react';
import {render, screen, waitFor, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeEach, describe, expect, it} from 'vitest';
import {AppRoot} from '../../../AppRoot';
import type {DraftEnvelope} from '../../../api/ApiClient';
import {ensureI18nInitialized} from '../../../localization/i18n';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {CENSUS_LIST_KEYS} from '../census/validate';
import {createEmptyDraft, STEP_IDS, type FacilityDraft} from '../../types';

/**
 * Organization Identification, switching between resolution methods. The rows a facility entered
 * under one method are kept when it selects another: only the selected method is what Link resolves
 * with, but the others are its own work and must still be there if it switches back.
 *
 * Imports from `shell` for the same reason walking-skeleton.test.tsx does: a test file is on
 * neither entry point's import graph.
 */
class RecordingClient extends MockApiClient {
  readonly saved: FacilityDraft[] = [];

  override async saveDraft(draft: FacilityDraft): Promise<DraftEnvelope> {
    this.saved.push(draft);
    return super.saveDraft(draft);
  }

  /** What the save for this step sent: the last draft saved while it was the step being left. */
  get locationOrgSave(): FacilityDraft['locationOrg'] | undefined {
    return this.saved[this.saved.length - 1]?.locationOrg;
  }
}

const DRAFT_KEY = 'nhsn-app-ui.mockDraft.MOCK-FACILITY-001';
const IDENTIFIER = {system: 'urn:oid:1.2.840.114350', code: 'ICU-1'};
const UNFINISHED_IDENTIFIER = {system: 'urn:oid:1.2.840.114350', code: ''};
const FHIR_PATH = "Location.name = 'Main Campus'";

// Leaving the step loads the next one's chunk and saves the draft; the first test in the file pays
// for both cold, which the default one-second wait does not always cover.
const SLOW = {timeout: 5000};

/** A draft that has legitimately reached the step: Epic, so the tabs are Location Identifier and Custom FHIRPath. */
function seedDraft(locationOrg: FacilityDraft['locationOrg']) {
  const draft: FacilityDraft = {
    ...createEmptyDraft(),
    currentStepId: 'location-org',
    unlockedStepIds: STEP_IDS.slice(0, STEP_IDS.indexOf('location-org') + 1),
    facilityInfo: {vendor: 'Epic', timeZone: 'America/New_York'},
    fhir: {
      fhirServerBaseUrl: 'https://ehr.example.org/fhir/r4',
      maxConcurrentRequests: 4,
      lagDuration: 'PT30M',
      connectionTested: true
    },
    census: {
      patientListIds: Object.fromEntries(CENSUS_LIST_KEYS.map((key, index) => [key, `epic-list-${index + 1}`])),
      acquisitionFrequency: 'PT1H0M'
    },
    locationOrg
  };
  window.localStorage.setItem(DRAFT_KEY, JSON.stringify(draft));
}

describe('Organization Identification step', () => {
  beforeEach(async () => {
    await ensureI18nInitialized();
    window.localStorage.clear();
    window.history.pushState({}, '', '/onboarding/location-org');
  });

  function open() {
    const client = new RecordingClient();
    render(<AppRoot client={client} baseUrl="/" />);
    return client;
  }

  const methodTab = async (name: string) =>
    within(await screen.findByRole('tablist', {name: 'Resolution Method'})).getByRole('tab', {name});

  async function continueToNextStep(user: ReturnType<typeof userEvent.setup>) {
    await user.click(screen.getByRole('button', {name: 'Continue'}));
    await waitFor(() => expect(window.location.pathname).toBe('/onboarding/hsloc'), SLOW);
  }

  it('keeps the rows under the method the facility switched away from', async () => {
    const user = userEvent.setup();
    seedDraft({method: 'location-identifier', locationIdentifiers: [IDENTIFIER]});
    const client = open();

    await user.click(await methodTab('Custom FHIRPath'));
    await waitFor(() => expect(document.querySelector('#custom-fhir-path')).not.toBeNull(), SLOW);
    await user.type(document.querySelector('#custom-fhir-path') as HTMLInputElement, FHIR_PATH);
    await continueToNextStep(user);

    await waitFor(() => expect(client.locationOrgSave?.method).toBe('custom-fhir-path'), SLOW);
    expect(client.locationOrgSave?.customFhirPath).toBe(FHIR_PATH);
    expect(client.locationOrgSave?.locationIdentifiers).toEqual([IDENTIFIER]);
  });

  it('shows the kept rows again when the facility switches back', async () => {
    const user = userEvent.setup();
    seedDraft({method: 'location-identifier', locationIdentifiers: [IDENTIFIER]});
    open();

    await user.click(await methodTab('Custom FHIRPath'));
    await user.click(await methodTab('Location Identifier'));

    expect(document.querySelector<HTMLInputElement>('#location-identifier-system-0')?.value).toBe(IDENTIFIER.system);
    expect(document.querySelector<HTMLInputElement>('#location-identifier-code-0')?.value).toBe(IDENTIFIER.code);
  });

  it('keeps an unfinished row under the other method, without letting it block Continue', async () => {
    const user = userEvent.setup();
    seedDraft({method: 'location-identifier', locationIdentifiers: [UNFINISHED_IDENTIFIER]});
    const client = open();

    await user.click(await methodTab('Custom FHIRPath'));
    await continueToNextStep(user);

    await waitFor(() => expect(client.locationOrgSave?.method).toBe('custom-fhir-path'), SLOW);
    expect(client.locationOrgSave?.locationIdentifiers).toEqual([UNFINISHED_IDENTIFIER]);
  });

  it('saves a change of method on its own, when the rows under the new method were already there', async () => {
    const user = userEvent.setup();
    // Both methods already hold data, so selecting the other one changes nothing but the method.
    seedDraft({method: 'location-identifier', locationIdentifiers: [IDENTIFIER], customFhirPath: FHIR_PATH});
    const client = open();

    await user.click(await methodTab('Custom FHIRPath'));
    await continueToNextStep(user);

    await waitFor(() => expect(client.locationOrgSave?.method).toBe('custom-fhir-path'), SLOW);
    expect(client.locationOrgSave?.customFhirPath).toBe(FHIR_PATH);
    expect(client.locationOrgSave?.locationIdentifiers).toEqual([IDENTIFIER]);
  });

  it('treats a change of method as an unsaved change when the facility leaves another way', async () => {
    const user = userEvent.setup();
    seedDraft({method: 'location-identifier', locationIdentifiers: [IDENTIFIER], customFhirPath: FHIR_PATH});
    const client = open();

    await user.click(await methodTab('Custom FHIRPath'));
    await user.click(screen.getByRole('button', {name: 'Back'}));

    // Asked, not silently dropped and not silently saved: the method is what Link resolves with.
    expect(await screen.findByText(/You have unsaved changes on this step/, undefined, SLOW)).toBeTruthy();
    expect(window.location.pathname).toBe('/onboarding/location-org');
    expect(client.saved).toEqual([]);
  });

  it('does not ask about unsaved changes when the facility switches method and back again', async () => {
    const user = userEvent.setup();
    seedDraft({method: 'location-identifier', locationIdentifiers: [IDENTIFIER], customFhirPath: FHIR_PATH});
    open();

    await user.click(await methodTab('Custom FHIRPath'));
    await user.click(await methodTab('Location Identifier'));
    await user.click(screen.getByRole('button', {name: 'Back'}));

    await waitFor(() => expect(window.location.pathname).toBe('/onboarding/census'), SLOW);
    expect(screen.queryByText(/You have unsaved changes on this step/)).toBeNull();
  });
});
