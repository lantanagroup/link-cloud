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

/** Answers each `listReports` call in turn from a script; the last answer repeats. */
class ScriptedReportsClient extends MockApiClient {
  calls = 0;

  constructor(private readonly answers: Array<ReportDetail[] | Error>) {
    super();
  }

  override async listReports(page: PageRequest): Promise<Paged<ReportDetail>> {
    const answer = this.answers[Math.min(this.calls, this.answers.length - 1)];
    this.calls += 1;
    if (answer instanceof Error) {
      throw answer;
    }
    return {items: answer, page: page.page, pageSize: page.pageSize, totalCount: answer.length};
  }
}

const DRAFT_KEY = 'nhsn-app-ui.mockDraft.MOCK-FACILITY-001';
const REPORT_ID = 'SIMULATED-REPORT-0001';
const SLOW = {timeout: 5000};
const NO_REPORTS = 'No reports have been generated yet.';
const UNAVAILABLE = 'The report service is unavailable.';

const REPORT: ReportDetail = {
  reportId: REPORT_ID,
  measures: ['Glycemic Control (simulated)'],
  patientCount: 1,
  startDate: '2026-10-01',
  endDate: '2026-10-31',
  createDate: '2026-11-01T12:00:00Z',
  status: 'Pending',
  measureMapping: []
};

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

/**
 * What the list shows for each way the report list can come back (LEGLINK-1762). An empty list
 * used to show nothing at all: the "no reports yet" message is a row of the table, and the table
 * was drawn only when it had rows.
 */
describe('Report Results, the report list', () => {
  beforeEach(async () => {
    await ensureI18nInitialized();
    window.localStorage.clear();
    seedDraft();
    window.history.pushState({}, '', '/onboarding/report-results');
  });

  const table = () => screen.queryByRole('table', {name: 'Report Results'});
  const reportLink = () => screen.queryByRole('button', {name: REPORT_ID});

  it('says there are no reports yet, under the table headers, once an empty list has loaded', async () => {
    const client = new SlowReportsClient();
    render(<AppRoot client={client} baseUrl="/" />);
    await screen.findByRole('button', {name: '+ Generate New Report'}, SLOW);

    // Not while the list is still on its way: nothing is known yet.
    expect(table()).toBeNull();
    expect(screen.queryByText(NO_REPORTS)).toBeNull();

    client.answer();

    expect(await screen.findByText(NO_REPORTS, undefined, SLOW)).toBeTruthy();
    expect(table()).not.toBeNull();
    expect(screen.getByRole('columnheader', {name: 'Report Id'})).toBeTruthy();
    expect(screen.getByRole('columnheader', {name: 'Status'})).toBeTruthy();
  });

  it('shows the error, and neither the table nor the message, when the list fails to load', async () => {
    render(<AppRoot client={new ScriptedReportsClient([new Error(UNAVAILABLE)])} baseUrl="/" />);

    expect((await screen.findAllByText(UNAVAILABLE, undefined, SLOW)).length).toBeGreaterThan(0);
    expect(table()).toBeNull();
    expect(screen.queryByText(NO_REPORTS)).toBeNull();
  });

  it('lists the reports, without the message, when there are some', async () => {
    render(<AppRoot client={new ScriptedReportsClient([[REPORT]])} baseUrl="/" />);

    await waitFor(() => expect(reportLink()).not.toBeNull(), SLOW);
    expect(table()).not.toBeNull();
    expect(screen.queryByText(NO_REPORTS)).toBeNull();
  });

  it('keeps the reports on screen when a refresh fails', async () => {
    const user = userEvent.setup();
    const client = new ScriptedReportsClient([[REPORT], new Error(UNAVAILABLE)]);
    render(<AppRoot client={client} baseUrl="/" />);
    await waitFor(() => expect(reportLink()).not.toBeNull(), SLOW);

    await user.click(screen.getByRole('button', {name: /Refresh/}));

    await waitFor(() => expect(client.calls).toBe(2), SLOW);
    expect((await screen.findAllByText(UNAVAILABLE, undefined, SLOW)).length).toBeGreaterThan(0);
    expect(reportLink()).not.toBeNull();
    expect(screen.queryByText(NO_REPORTS)).toBeNull();
  });
});
