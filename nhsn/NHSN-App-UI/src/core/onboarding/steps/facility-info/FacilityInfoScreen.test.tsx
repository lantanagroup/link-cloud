import i18n from 'i18next';
import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {ReportingPlan, UserInfoResponse} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {ROOT_BASE_URL} from '../../../routing/constants';
import {createMemoryHistory} from '../../../routing/history';
import {RouterProvider} from '../../../routing/RouterProvider';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {FacilityInfoScreen} from './FacilityInfoScreen';

const USER: UserInfoResponse = {
  accessState: 'Allowed',
  email: 'admin@example.invalid',
  name: 'Admin',
  isFacilityAdmin: true,
  isOnboarded: false,
  hasFacility: true,
  facilityId: 'FAC-1',
  facilityName: 'XYZ Facility',
  groups: [],
  availableNavigation: [],
  vendor: 'Epic'
};

const PLAN: ReportingPlan = {
  rows: [
    {
      month: 'September',
      monthNumber: 9,
      year: 2026,
      measures: [
        {name: 'Glycemic Control Module', frequency: 'Monthly'},
        {name: 'Respiratory Pathogens Surveillance (RPS)', frequency: 'Daily'}
      ]
    }
  ]
};

function renderScreen(plan: ReportingPlan) {
  const client = new MockApiClient();
  vi.spyOn(client, 'getReportingPlan').mockResolvedValue(plan);
  vi.spyOn(client, 'getOnboardingTasks').mockResolvedValue([{key: 'Facility', status: 'Ready'}]);
  const queryClient = new QueryClient({defaultOptions: {queries: {retry: false}}});
  render(
    <QueryClientProvider client={queryClient}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <RouterProvider baseUrl={ROOT_BASE_URL} history={createMemoryHistory('/onboarding/facility')} user={USER}>
            <FacilityInfoScreen user={USER} />
          </RouterProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
}

describe('FacilityInfoScreen', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  });
  beforeEach(() => window.localStorage.clear());

  it('lays the screen out as the design does, with only what the design shows', async () => {
    renderScreen(PLAN);

    expect(await screen.findByRole('heading', {name: 'Facility Details', level: 1})).toBeTruthy();
    expect(screen.getByText('Confirm your facility and the time zone NHSN uses for it.')).toBeTruthy();
    expect(screen.getByText('XYZ Facility')).toBeTruthy();
    expect(screen.getByRole('heading', {name: 'Facility'})).toBeTruthy();
    expect(screen.getByRole('heading', {name: 'Your reporting plan'})).toBeTruthy();
    expect(screen.queryByText('Recommended support')).toBeNull();

    const table = await screen.findByRole('table');
    expect(within(table).getAllByRole('columnheader').map(header => header.textContent)).toEqual(['Month', 'Module', 'Measure']);
    expect(within(table).getAllByRole('row')).toHaveLength(2);
    expect(within(table).getByText('Sep 2026')).toBeTruthy();
    expect(within(table).getByText('ACH Daily')).toBeTruthy();

    expect(screen.getByRole('button', {name: 'Approve reporting plan'})).toBeTruthy();
    expect(screen.getByRole('button', {name: 'What do I do if the plan is inaccurate?'})).toBeTruthy();
    // Not in the design: the EHR system row, the PDF's DMRP intro and the acknowledgement checkbox.
    expect(screen.queryByText('EHR System:')).toBeNull();
    expect(screen.queryByText(/Confirm Your Digital Measure Reporting Plan/)).toBeNull();
    expect(screen.queryByRole('checkbox')).toBeNull();
  });

  it('opens the inaccurate-plan help and approves the plan', async () => {
    renderScreen(PLAN);
    await userEvent.click(await screen.findByRole('button', {name: 'What do I do if the plan is inaccurate?'}));
    expect(await screen.findByText('Correct the plan in the NHSN application. Nothing here changes it.')).toBeTruthy();
    await userEvent.click(screen.getByRole('button', {name: 'Close'}));

    await userEvent.click(screen.getByRole('button', {name: 'Approve reporting plan'}));
    expect(await screen.findByText('Reporting plan approved')).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Withdraw approval'})).toBeTruthy();
    expect(screen.getByText(/This counts as item 4 when you finish onboarding\./)).toBeTruthy();
  });

  it('holds Next back until the task is complete', async () => {
    renderScreen(PLAN);
    const next = await screen.findByRole('button', {name: /Next: Set Up Server Connection/});
    expect((next as HTMLButtonElement).disabled || next.getAttribute('aria-disabled') === 'true').toBe(true);
  });

  it('says the plan is not available, and keeps the acknowledgement locked, when there are no rows', async () => {
    renderScreen({rows: []});
    expect(await screen.findByText('Your reporting plan isn’t available yet')).toBeTruthy();
    expect((screen.getByRole('button', {name: 'Approve reporting plan'}) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.queryByRole('table')).toBeNull();
  });
});
