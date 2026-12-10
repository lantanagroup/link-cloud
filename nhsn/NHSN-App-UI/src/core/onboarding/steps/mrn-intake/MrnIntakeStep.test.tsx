import React from 'react';
import {render, screen, waitFor, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeEach, describe, expect, it} from 'vitest';
import {AppRoot} from '../../../AppRoot';
import type {MrnIntake} from '../../../api/contracts';
import {ensureI18nInitialized} from '../../../localization/i18n';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {CENSUS_LIST_KEYS} from '../census/validate';
import {createEmptyDraft, STEP_IDS, type FacilityDraft} from '../../types';

/**
 * MRN Identifier Intake, and the rule it asks for. A rule tells NHSN which of several MRN-like
 * identifiers is the usable one, so it is asked only of a facility that has not said it has a
 * single MRN (LEGLINK-1767).
 *
 * Imports from `shell` for the same reason walking-skeleton.test.tsx does: a test file is on
 * neither entry point's import graph.
 */
class RecordingClient extends MockApiClient {
  readonly savedIntakes: MrnIntake[] = [];
  completions = 0;

  override async saveMrnIntake(intake?: MrnIntake): Promise<void> {
    if (intake) {
      this.savedIntakes.push(intake);
    }
    return super.saveMrnIntake();
  }

  override async completeOnboarding() {
    this.completions += 1;
    return super.completeOnboarding();
  }
}

const DRAFT_KEY = 'nhsn-app-ui.mockDraft.MOCK-FACILITY-001';
const REPORT_ID = 'SIMULATED-REPORT-0001';
const MULTIPLE_MRN = /multiple MRN-like patient identifiers/;
const VARIES_BY_FACILITY = /vary by facility\/campus\/setting/;
const CHANGES_OVER_TIME = /change over time for the same patient/;
const RULE_REQUIRED = 'Please add at least one rule.';

// The step loads three things before it renders, and leaving it loads the next step's chunk; the
// first test in the file pays for both cold, which the default one-second wait does not always
// cover.
const SLOW = {timeout: 5000};

/** A draft that has legitimately reached the step: every earlier gate satisfied. */
function seedDraft() {
  const draft: FacilityDraft = {
    ...createEmptyDraft(),
    currentStepId: 'mrn-intake',
    unlockedStepIds: STEP_IDS.slice(0, STEP_IDS.indexOf('mrn-intake') + 1),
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
    hsloc: {mappings: [{sourceCode: 'ICU-1', hslocCode: '1027-2'}]},
    encounter: {codeSystems: ['http://mysite.org/fhir/encounter-type'], mappings: []},
    report: {
      measures: ['Glycemic Control (simulated)'],
      startDate: '2026-10-01',
      endDate: '2026-10-31',
      patientIds: ['patient-001'],
      lastRequestedReportId: REPORT_ID
    },
    reportResults: {
      accuracyAcknowledged: true,
      requestedMeasuresByReportId: {[REPORT_ID]: ['Glycemic Control (simulated)']}
    }
  };
  window.localStorage.setItem(DRAFT_KEY, JSON.stringify(draft));
}

describe('MRN Identifier Intake step', () => {
  beforeEach(async () => {
    await ensureI18nInitialized();
    window.localStorage.clear();
    seedDraft();
    window.history.pushState({}, '', '/onboarding/mrn-intake');
  });

  function open() {
    const client = new RecordingClient();
    render(<AppRoot client={client} baseUrl="/" />);
    return client;
  }

  async function answer(user: ReturnType<typeof userEvent.setup>, question: RegExp, choice: 'Yes' | 'No') {
    const tabs = await screen.findByRole('tablist', {name: question}, SLOW);
    await user.click(within(tabs).getByRole('tab', {name: choice}));
  }

  const completeEnrollment = (user: ReturnType<typeof userEvent.setup>) =>
    user.click(screen.getByRole('button', {name: 'Complete Enrollment'}));

  // The marker is an icon, not text, so it is found by its class.
  const ruleSectionIsMarkedRequired = () =>
    screen
      .getByText(/RULE TO IDENTIFY THE USABLE MRN/)
      .closest('div')!
      .querySelector('.nhsn-link__required-asterisk') !== null;

  it('completes enrollment without a rule for a facility that has only one MRN', async () => {
    const user = userEvent.setup();
    const client = open();

    await answer(user, MULTIPLE_MRN, 'No');
    await answer(user, VARIES_BY_FACILITY, 'No');
    await answer(user, CHANGES_OVER_TIME, 'No');
    await completeEnrollment(user);

    await waitFor(() => expect(window.location.pathname).toBe('/onboarding/complete'), SLOW);
    expect(screen.queryByText(RULE_REQUIRED)).toBeNull();
    expect(client.savedIntakes).toHaveLength(1);
    expect(client.savedIntakes[0].hasMultipleMrn).toBe(false);
    expect(client.savedIntakes[0].rules).toEqual([]);
    expect(client.completions).toBe(1);
  });

  it('still asks a facility with multiple MRNs for a rule', async () => {
    const user = userEvent.setup();
    const client = open();

    await answer(user, MULTIPLE_MRN, 'Yes');
    await answer(user, VARIES_BY_FACILITY, 'No');
    await answer(user, CHANGES_OVER_TIME, 'No');
    await completeEnrollment(user);

    expect(await screen.findByText(RULE_REQUIRED)).toBeTruthy();
    expect(window.location.pathname).toBe('/onboarding/mrn-intake');
    expect(client.savedIntakes).toEqual([]);
    expect(client.completions).toBe(0);
  });

  it('still asks for a rule while the multiple-MRN question is unanswered', async () => {
    const user = userEvent.setup();
    open();

    await answer(user, VARIES_BY_FACILITY, 'No');
    await answer(user, CHANGES_OVER_TIME, 'No');
    await completeEnrollment(user);

    expect(await screen.findByText(RULE_REQUIRED)).toBeTruthy();
  });

  it('drops the rule error as soon as the facility says it has only one MRN', async () => {
    const user = userEvent.setup();
    open();

    await answer(user, VARIES_BY_FACILITY, 'No');
    await answer(user, CHANGES_OVER_TIME, 'No');
    await completeEnrollment(user);
    expect(await screen.findByText(RULE_REQUIRED)).toBeTruthy();

    await answer(user, MULTIPLE_MRN, 'No');

    await waitFor(() => expect(screen.queryByText(RULE_REQUIRED)).toBeNull());
  });

  it('marks the rule section required only while a rule is required', async () => {
    const user = userEvent.setup();
    open();

    await screen.findByRole('tablist', {name: MULTIPLE_MRN}, SLOW);
    expect(ruleSectionIsMarkedRequired()).toBe(true);

    await answer(user, MULTIPLE_MRN, 'No');
    expect(ruleSectionIsMarkedRequired()).toBe(false);
    // The section itself stays: a single-MRN facility may still add a rule.
    expect(screen.getByRole('button', {name: '+ Add Rule'})).toBeTruthy();

    await answer(user, MULTIPLE_MRN, 'Yes');
    expect(ruleSectionIsMarkedRequired()).toBe(true);
  });

  it('still wants a value on a rule a single-MRN facility chose to add', async () => {
    const user = userEvent.setup();
    const client = open();

    await answer(user, MULTIPLE_MRN, 'No');
    await answer(user, VARIES_BY_FACILITY, 'No');
    await answer(user, CHANGES_OVER_TIME, 'No');
    await user.click(screen.getByRole('button', {name: '+ Add Rule'}));
    await completeEnrollment(user);

    expect(await screen.findByText('Please fill the required field.')).toBeTruthy();
    expect(window.location.pathname).toBe('/onboarding/mrn-intake');
    expect(client.savedIntakes).toEqual([]);
  });
});
