import i18n from 'i18next';
import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen, within} from '@testing-library/react';
import {beforeAll, describe, expect, it} from 'vitest';
import type {ReportingPlan} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {ReportingPlanTable} from './ReportingPlanTable';

const PLAN: ReportingPlan = {
  rows: [
    {
      month: 'September',
      monthNumber: 9,
      year: 2026,
      measures: [
        {name: 'Glycemic Control Module', frequency: 'Monthly'},
        {name: 'Respiratory Pathogens Surveillance (RPS)', frequency: 'Daily'},
        {name: 'Something else', frequency: null}
      ]
    },
    {month: 'October', monthNumber: 10, year: 2026, measures: [{name: 'Sepsis', frequency: 'Weekly'}]}
  ]
};

function renderTable(plan: ReportingPlan) {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <ReportingPlanTable plan={plan} />
    </QueryClientProvider>
  );
}

describe('ReportingPlanTable', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  });

  it('shows each month once, on its first measure, with one row per measure', async () => {
    renderTable(PLAN);
    const grid = await screen.findByRole('table');

    expect(within(grid).getAllByRole('row')).toHaveLength(5);
    expect(within(grid).getAllByText('Sep 2026')).toHaveLength(1);
    expect(within(grid).getAllByText('Oct 2026')).toHaveLength(1);
  });

  it('labels Daily and Monthly, shows other frequencies as sent, and flags a missing one', async () => {
    renderTable(PLAN);
    const grid = await screen.findByRole('table');

    expect(within(grid).getByText('ACH Monthly')).toBeTruthy();
    expect(within(grid).getByText('ACH Daily')).toBeTruthy();
    expect(within(grid).getByText('Weekly')).toBeTruthy();
    expect(within(grid).getByText('Not provided')).toBeTruthy();
  });

  it('has no data rows for an empty plan', async () => {
    renderTable({rows: []});
    const grid = await screen.findByRole('table');

    expect(within(grid).getAllByRole('row')).toHaveLength(1);
  });
});
