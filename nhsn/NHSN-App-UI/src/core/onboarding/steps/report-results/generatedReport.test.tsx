import React from 'react';
import {render, screen, waitFor} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeEach, describe, expect, it} from 'vitest';
import {AppRoot} from '../../../AppRoot';
import {ensureI18nInitialized} from '../../../localization/i18n';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {CENSUS_LIST_KEYS} from '../census/validate';
import {createEmptyDraft, STEP_IDS, type FacilityDraft} from '../../types';

/**
 * A report generated in mock mode, followed through the wizard (LEGLINK-1771). Report Results
 * used to be a dead end there: the mock listed no reports whatever had been requested, so there
 * was nothing to open, and no report to acknowledge, without which Continue refuses.
 *
 * Imports from `shell` for the same reason walking-skeleton.test.tsx does: a test file is on
 * neither entry point's import graph.
 */
/**
 * Says when a report's acknowledgement has been answered. The box is enabled as soon as the
 * report is listed, which is before that answer is back, and a tick made in between is
 * overwritten when it lands: the box clears and Continue stays put, though the acknowledgement
 * may already have been sent. That is the step's own race, not the mock's, and nothing on screen
 * marks the moment; a test that ticks has to wait for it here.
 */
class WatchedClient extends MockApiClient {
  readonly acknowledgementAnswered = new Set<string>();

  override async getReportAcknowledgement(reportId: string): Promise<boolean | null> {
    const answer = await super.getReportAcknowledgement(reportId);
    this.acknowledgementAnswered.add(reportId);
    return answer;
  }
}

const DRAFT_KEY = 'nhsn-app-ui.mockDraft.MOCK-FACILITY-001';
const ACKNOWLEDGE = 'I acknowledge that the generated reports are accurate.';
const NOT_ACKNOWLEDGED = 'Please acknowledge that the generated reports are accurate before continuing.';
const SLOW = {timeout: 5000};
const WALK = 30_000;

/** Everything before Generate Test Report is complete, and the report form is filled in. */
function seedDraft() {
  const draft: FacilityDraft = {
    ...createEmptyDraft(),
    currentStepId: 'report',
    unlockedStepIds: STEP_IDS.slice(0, STEP_IDS.indexOf('report') + 1),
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
      patientIds: ['patient-001']
    }
  };
  window.localStorage.setItem(DRAFT_KEY, JSON.stringify(draft));
}

const onStep = (step: string) =>
  waitFor(() => expect(window.location.pathname).toBe(`/onboarding/${step}`), SLOW);
const reportLink = (reportId: string) => screen.findByRole('button', {name: reportId}, SLOW);
const acknowledgement = async () =>
  (await screen.findByRole('checkbox', {name: ACKNOWLEDGE}, SLOW)) as HTMLInputElement;

describe('A report generated in mock mode', () => {
  let client: WatchedClient;
  let user: ReturnType<typeof userEvent.setup>;

  /** Presses Generate Report on the Generate Test Report step and waits to land on Report Results. */
  async function generateReport() {
    await user.click(await screen.findByRole('button', {name: 'Generate Report'}, SLOW));
    await onStep('report-results');
  }

  /** Ticks the acknowledgement for `reportId`, once its current answer is in (see WatchedClient). */
  async function acknowledge(reportId: string) {
    await reportLink(reportId);
    await waitFor(() => expect(client.acknowledgementAnswered.has(reportId)).toBe(true), SLOW);
    // One more turn, for the answer to reach the box.
    await new Promise(resolve => setTimeout(resolve, 0));
    const box = await acknowledgement();
    expect(box.disabled).toBe(false);
    expect(box.checked).toBe(false);
    await user.click(box);
  }

  beforeEach(async () => {
    await ensureI18nInitialized();
    window.localStorage.clear();
    seedDraft();
    window.history.pushState({}, '', '/onboarding/report');
    client = new WatchedClient();
    user = userEvent.setup();
    render(<AppRoot client={client} baseUrl="/" />);
    // The measures on offer have to be in before a request can name the dQM behind the one chosen.
    await screen.findByText('Glycemic Control (simulated)', undefined, SLOW);
  });

  it('is listed on Report Results, for the measure it was requested for', async () => {
    await generateReport();

    await reportLink('SIMULATED-REPORT-0001');
    expect(screen.getByText('Glycemic Control (simulated)')).toBeTruthy();
    expect(screen.queryByText('No reports have been generated yet.')).toBeNull();
    expect((await client.listReports({page: 1, pageSize: 50})).items[0].measures).toEqual([
      'NHSNGlycemicControlHypoglycemicInitialPopulation'
    ]);
  }, WALK);

  it('opens in the detail view, with its patients', async () => {
    await generateReport();

    await user.click(await reportLink('SIMULATED-REPORT-0001'));

    expect(await screen.findByRole('heading', {name: /Report Details/}, SLOW)).toBeTruthy();
    expect((await screen.findAllByText('SIMULATED-PATIENT-0001', undefined, SLOW)).length).toBeGreaterThan(0);
  }, WALK);

  it('can be acknowledged, which lets Continue through to MRN Identifier Intake', async () => {
    await generateReport();

    await acknowledge('SIMULATED-REPORT-0001');
    await user.click(screen.getByRole('button', {name: 'Continue'}));

    await onStep('mrn-intake');
    expect(await client.getReportAcknowledgement('SIMULATED-REPORT-0001')).toBe(true);
  }, WALK);

  it('asks for the acknowledgement again once a newer report is generated', async () => {
    await generateReport();
    await acknowledge('SIMULATED-REPORT-0001');
    await user.click(screen.getByRole('button', {name: 'Continue'}));
    await onStep('mrn-intake');

    // Back to Report Results, where the first report is still acknowledged...
    await user.click(await screen.findByRole('button', {name: 'Back'}, SLOW));
    await onStep('report-results');
    await waitFor(async () => expect((await acknowledgement()).checked).toBe(true), SLOW);

    // ...then a second report, which nobody has acknowledged.
    await user.click(screen.getByRole('button', {name: '+ Generate New Report'}));
    await onStep('report');
    await generateReport();
    await reportLink('SIMULATED-REPORT-0002');
    await waitFor(async () => expect((await acknowledgement()).checked).toBe(false), SLOW);

    await user.click(screen.getByRole('button', {name: 'Continue'}));

    expect((await screen.findAllByText(NOT_ACKNOWLEDGED, undefined, SLOW)).length).toBeGreaterThan(0);
    expect(window.location.pathname).toBe('/onboarding/report-results');
    expect(await client.getReportAcknowledgement('SIMULATED-REPORT-0002')).toBeNull();
  }, WALK);
});
