import React from 'react';
import {render, screen, waitFor, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeEach, describe, expect, it} from 'vitest';
import {AppRoot} from '../../../AppRoot';
import type {ReportingPlan} from '../../../api/contracts';
import {ensureI18nInitialized} from '../../../localization/i18n';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {createEmptyDraft, STEP_IDS} from '../../types';
import {toTableRows} from './ReportingPlanStep';

/**
 * The Reporting Plan step, rendered against the plan the server gives. The mock client always
 * answers a full six-month plan, so the other answers a real facility gets - no plan yet, and a
 * plan that could not be read - are injected here.
 *
 * Imports from `shell` for the same reason walking-skeleton.test.tsx does: a test file is on
 * neither entry point's import graph.
 */
type Answer = ReportingPlan | Error | Promise<ReportingPlan>;

class PlanClient extends MockApiClient {
  calls = 0;

  constructor(private readonly answers: Answer[]) {
    super();
  }

  override async getReportingPlan(): Promise<ReportingPlan> {
    const answer = this.answers[Math.min(this.calls, this.answers.length - 1)];
    this.calls++;
    if (answer instanceof Error) {
      throw answer;
    }
    return answer;
  }
}

const NO_PLAN: ReportingPlan = {rows: []};

const PLAN: ReportingPlan = {
  rows: [
    {year: 2026, month: 12, measures: ['Glycemic Control', 'Acute Care Hospital Monthly'], projected: false},
    {year: 2027, month: 1, measures: ['Glycemic Control', 'Acute Care Hospital Monthly'], projected: true}
  ]
};

const NO_PLAN_COPY = /No reporting plan is on record for your facility yet/;

describe('Reporting Plan step', () => {
  beforeEach(async () => {
    await ensureI18nInitialized();
    window.localStorage.clear();
    window.localStorage.setItem(
      'nhsn-app-ui.mockDraft.MOCK-FACILITY-001',
      JSON.stringify({
        ...createEmptyDraft(),
        currentStepId: 'reporting-plan',
        unlockedStepIds: STEP_IDS.slice(0, STEP_IDS.indexOf('reporting-plan') + 1)
      })
    );
    window.history.pushState({}, '', '/onboarding/reporting-plan');
  });

  function open(...answers: Answer[]) {
    const client = new PlanClient(answers);
    render(<AppRoot client={client} baseUrl="/" />);
    return client;
  }

  const continueButton = () => screen.getByRole('button', {name: 'Continue'}) as HTMLButtonElement;

  it("shows the facility's own plan, one row per reporting period", async () => {
    open(PLAN);

    const table = await screen.findByRole('table', {name: 'Facility Reporting Plan'});
    const [december, january] = within(table).getAllByRole('row').slice(1);

    expect(within(december).getByText('December')).toBeTruthy();
    expect(within(december).getByText('2026')).toBeTruthy();
    expect(within(december).getAllByRole('listitem').map(item => item.textContent)).toEqual([
      'Acute Care Hospital Monthly',
      'Glycemic Control'
    ]);
    expect(within(january).getByText('January')).toBeTruthy();
    expect(within(january).getByText('2027')).toBeTruthy();
  });

  it('marks a projected period as projected, and says what that means', async () => {
    open(PLAN);

    const table = await screen.findByRole('table', {name: 'Facility Reporting Plan'});
    const [december, january] = within(table).getAllByRole('row').slice(1);

    expect(within(december).queryByText('Projected')).toBeNull();
    expect(within(january).getByText('Projected')).toBeTruthy();
    expect(screen.getByText(/Projected months assume your facility's current enrollment continues/)).toBeTruthy();
  });

  it('says nothing about projection when every period is on record', async () => {
    open({rows: [PLAN.rows[0]]});

    await screen.findByRole('table', {name: 'Facility Reporting Plan'});

    expect(screen.queryByText(/Projected months assume/)).toBeNull();
  });

  it('says so when the facility has no plan on record, and still lets it continue', async () => {
    const user = userEvent.setup();
    open(NO_PLAN);

    expect(await screen.findByText(NO_PLAN_COPY)).toBeTruthy();
    expect(screen.queryByRole('table')).toBeNull();
    expect(continueButton().disabled).toBe(false);

    await user.click(continueButton());
    await waitFor(() => expect(window.location.pathname).toBe('/onboarding/facility-info'));
  });

  it('says the plan could not be read when the request fails, and still lets it continue', async () => {
    open(new Error('DMRP returned 502.'));

    const alert = await screen.findByRole('alert');
    expect(alert.textContent).toContain('The reporting plan could not be retrieved.');
    expect(screen.queryByRole('table')).toBeNull();
    expect(screen.queryByText(NO_PLAN_COPY)).toBeNull();
    expect(continueButton().disabled).toBe(false);
  });

  it('reads the plan again on a return visit, since saving the next step is what creates it', async () => {
    const user = userEvent.setup();
    let answerSecondRead: (plan: ReportingPlan) => void = () => undefined;
    const secondRead = new Promise<ReportingPlan>(resolve => {
      answerSecondRead = resolve;
    });
    const client = open(NO_PLAN, secondRead);

    expect(await screen.findByText(NO_PLAN_COPY)).toBeTruthy();

    await user.click(continueButton());
    await waitFor(() => expect(window.location.pathname).toBe('/onboarding/facility-info'));
    await user.click(await screen.findByRole('button', {name: 'Back'}));

    // Back on the step with the second read still unanswered: the first visit's "no plan" must
    // not be on screen, because by now it may no longer be true.
    await waitFor(() => expect(client.calls).toBe(2));
    expect(window.location.pathname).toBe('/onboarding/reporting-plan');
    expect(screen.queryByText(NO_PLAN_COPY)).toBeNull();

    answerSecondRead(PLAN);
    expect(await screen.findByRole('table', {name: 'Facility Reporting Plan'})).toBeTruthy();
  });
});

describe('toTableRows', () => {
  it('drops a row it could not show honestly', () => {
    const rows = toTableRows({
      rows: [
        {year: 2026, month: 0, measures: ['Glycemic Control'], projected: false},
        {year: 2026, month: 13, measures: ['Glycemic Control'], projected: false},
        {year: 2026, month: 11, measures: [], projected: false},
        {year: 2026, month: 12, measures: ['Glycemic Control'], projected: false}
      ]
    });

    expect(rows.map(row => row.id)).toEqual(['2026-12']);
  });

  it('has no rows before the plan has loaded', () => {
    expect(toTableRows(undefined)).toEqual([]);
  });
});
