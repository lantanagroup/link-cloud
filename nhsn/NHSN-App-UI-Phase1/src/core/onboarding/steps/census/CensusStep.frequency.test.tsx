import React from 'react';
import {render, screen, waitFor} from '@testing-library/react';
import {beforeEach, describe, expect, it} from 'vitest';
import {AppRoot} from '../../../AppRoot';
import {ensureI18nInitialized} from '../../../localization/i18n';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {createEmptyDraft, STEP_IDS, type FacilityDraft} from '../../types';

/**
 * What the census frequency's two boxes are called (LEGLINK-1769). The heading over them names
 * the group. It used to be bound to Hours as well, so Hours was announced as "Census Acquisition
 * Frequency Hours" while Minutes was plain "Minutes".
 *
 * Imports from `shell` for the same reason walking-skeleton.test.tsx does: a test file is on
 * neither entry point's import graph.
 */
const DRAFT_KEY = 'nhsn-app-ui.mockDraft.MOCK-FACILITY-001';
const HEADING = 'Census Acquisition Frequency';
const SLOW = {timeout: 5000};

function seedDraft() {
  const draft: FacilityDraft = {
    ...createEmptyDraft(),
    currentStepId: 'census',
    unlockedStepIds: STEP_IDS.slice(0, STEP_IDS.indexOf('census') + 1),
    facilityInfo: {vendor: 'Epic', timeZone: 'America/New_York'},
    fhir: {
      fhirServerBaseUrl: 'https://ehr.example.org/fhir/r4',
      maxConcurrentRequests: 4,
      lagDuration: 'PT30M',
      connectionTested: true
    }
  };
  window.localStorage.setItem(DRAFT_KEY, JSON.stringify(draft));
}

describe('Patients of Interest, acquisition frequency', () => {
  beforeEach(async () => {
    await ensureI18nInitialized();
    window.localStorage.clear();
    seedDraft();
    window.history.pushState({}, '', '/onboarding/census');
    render(<AppRoot client={new MockApiClient()} baseUrl="/" />);
    await waitFor(() => expect(screen.getByRole('group', {name: HEADING})).toBeTruthy(), SLOW);
  });

  it('calls each box by its own name and nothing more', () => {
    expect(screen.getByRole('spinbutton', {name: 'Hours'}).id).toBe('census-frequency-hours');
    expect(screen.getByRole('spinbutton', {name: 'Minutes'}).id).toBe('census-frequency-minutes');
  });

  it('keeps both boxes in the group the heading names', () => {
    const group = screen.getByRole('group', {name: HEADING});

    expect(group.contains(screen.getByRole('spinbutton', {name: 'Hours'}))).toBe(true);
    expect(group.contains(screen.getByRole('spinbutton', {name: 'Minutes'}))).toBe(true);
  });
});
