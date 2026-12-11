import React from 'react';
import {render, screen, waitFor} from '@testing-library/react';
import {beforeEach, describe, expect, it} from 'vitest';
import {AppRoot} from '../../../AppRoot';
import {ensureI18nInitialized} from '../../../localization/i18n';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {createEmptyDraft, STEP_IDS, type FacilityDraft} from '../../types';

/**
 * What the lag duration's three boxes are called (LEGLINK-1769). The heading over them names the
 * group. It used to be bound to Days as well, so Days alone was announced with the heading in
 * front of its own name - twice over in a browser, where the tooltip button inside the heading
 * carries the same text.
 *
 * jsdom does not compute names quite as a browser does (it reads the tooltip button as its "?"),
 * so these pin the shape - each box by its own name, the group by the heading - rather than the
 * exact string a screen reader spoke before the fix.
 *
 * Imports from `shell` for the same reason walking-skeleton.test.tsx does: a test file is on
 * neither entry point's import graph.
 */
const DRAFT_KEY = 'nhsn-app-ui.mockDraft.MOCK-FACILITY-001';
const HEADING = 'Patient Resource Acquisition Lag Duration';
const SLOW = {timeout: 5000};

function seedDraft() {
  const draft: FacilityDraft = {
    ...createEmptyDraft(),
    currentStepId: 'fhir',
    unlockedStepIds: STEP_IDS.slice(0, STEP_IDS.indexOf('fhir') + 1),
    facilityInfo: {vendor: 'Epic', timeZone: 'America/New_York'}
  };
  window.localStorage.setItem(DRAFT_KEY, JSON.stringify(draft));
}

describe('FHIR Server Information, lag duration', () => {
  beforeEach(async () => {
    await ensureI18nInitialized();
    window.localStorage.clear();
    seedDraft();
    window.history.pushState({}, '', '/onboarding/fhir');
    render(<AppRoot client={new MockApiClient()} baseUrl="/" />);
    await waitFor(() => expect(screen.getByRole('group', {name: /Lag Duration/})).toBeTruthy(), SLOW);
  });

  it('calls each box by its own name and nothing more', () => {
    expect(screen.getByRole('spinbutton', {name: 'Days'}).id).toBe('lagDays');
    expect(screen.getByRole('spinbutton', {name: 'Hours'}).id).toBe('lagHours');
    expect(screen.getByRole('spinbutton', {name: 'Minutes'}).id).toBe('lagMinutes');
  });

  it('names the group by the heading alone, without the tooltip or the required marker', () => {
    const group = screen.getByRole('group', {name: HEADING});

    expect(group.contains(screen.getByRole('spinbutton', {name: 'Days'}))).toBe(true);
    expect(group.contains(screen.getByRole('spinbutton', {name: 'Minutes'}))).toBe(true);
  });

  it('still offers the tooltip under the heading\'s name', () => {
    expect(screen.getByRole('button', {name: HEADING})).toBeTruthy();
  });
});
