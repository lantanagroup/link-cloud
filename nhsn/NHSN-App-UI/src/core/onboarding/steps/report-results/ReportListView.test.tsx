import React from 'react';
import {render, screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeEach, describe, expect, it} from 'vitest';
import {AppRoot} from '../../../AppRoot';
import type {Paged, PageRequest, ReportDetail} from '../../../api/contracts';
import {ensureI18nInitialized} from '../../../localization/i18n';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {CENSUS_LIST_KEYS} from '../census/validate';
import {createEmptyDraft, STEP_IDS, type FacilityDraft} from '../../types';

/**
 * Arriving on Report Results (LEGLINK-1765). "+ Generate New Report" is held back until the report
 * list has loaded. It used to be held back by styling alone, so it reported itself enabled, and a
 * press in that window did nothing at all: no navigation, no dialog, no message.
 *
 * Imports from `shell` for the same reason walking-skeleton.test.tsx does: a test file is on
 * neither entry point's import graph.
 */
class SlowReportsClient extends MockApiClient {
  private release: (() => void) | undefined;
  private readonly held = new Promise<void>(resolve => {
    this.release = resolve;
  });

  /** Lets the report list answer. */
  answer() {
    this.release?.();
  }

  override async listReports(page: PageRequest): Promise<Paged<ReportDetail>> {
    await this.held;
    return super.listReports(page);
  }
}

const DRAFT_KEY = 'nhsn-app-ui.mockDraft.MOCK-FACILITY-001';
const REPORT_ID = 'SIMULATED-REPORT-0001';
const SLOW = {timeout: 5000};

function seedDraft() {
  const draft: FacilityDraft = {
    ...createEmptyDraft(),
    currentStepId: 'report-results',
    unlockedStepIds: STEP_IDS.slice(0, STEP_IDS.indexOf('report-results') + 1),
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
    }
  };
  window.localStorage.setItem(DRAFT_KEY, JSON.stringify(draft));
}

describe('Report Results, on arrival', () => {
  beforeEach(async () => {
    await ensureI18nInitialized();
    window.localStorage.clear();
    seedDraft();
    window.history.pushState({}, '', '/onboarding/report-results');
  });

  const generateNew = async () =>
    (await screen.findByRole('button', {name: '+ Generate New Report'}, SLOW)) as HTMLButtonElement;

  it('holds "Generate New Report" back as a disabled button until the report list has loaded', async () => {
    const client = new SlowReportsClient();
    render(<AppRoot client={client} baseUrl="/" />);

    // Disabled in fact, not only in appearance: this is what a screen reader announces, and what
    // an automated click waits on.
    expect((await generateNew()).disabled).toBe(true);

    client.answer();

    await waitFor(async () => expect((await generateNew()).disabled).toBe(false), SLOW);
  });

  it('navigates on the first press once the button is available', async () => {
    const user = userEvent.setup();
    const client = new SlowReportsClient();
    render(<AppRoot client={client} baseUrl="/" />);
    await generateNew();
    client.answer();
    await waitFor(async () => expect((await generateNew()).disabled).toBe(false), SLOW);

    await user.click(await generateNew());

    await waitFor(() => expect(window.location.pathname).toBe('/onboarding/report'), SLOW);
  });

  it('leaves Back usable while the report list is still loading', async () => {
    const user = userEvent.setup();
    render(<AppRoot client={new SlowReportsClient()} baseUrl="/" />);
    await generateNew();

    await user.click(screen.getByRole('button', {name: 'Back'}));

    await waitFor(() => expect(window.location.pathname).toBe('/onboarding/report'), SLOW);
  });
});
