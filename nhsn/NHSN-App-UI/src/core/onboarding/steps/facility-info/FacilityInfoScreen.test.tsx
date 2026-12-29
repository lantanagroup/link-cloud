import i18n from 'i18next';
import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {act, render, screen, waitFor, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type {ReactNode} from 'react';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {ReportingPlan, UserInfoResponse} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {HelpProvider} from '../../../help';
import {TaskFooterHost, TaskFooterProvider} from '../../TaskFooterHost';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {ROOT_BASE_URL, ROUTE_ID} from '../../../routing/constants';
import {createMemoryHistory} from '../../../routing/history';
import {RouterProvider, useRouter} from '../../../routing/RouterProvider';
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

/** Stands in for the sidebar and header links, which navigate without going through the footer. */
function OtherExit() {
  const {navigate} = useRouter();
  return <button onClick={() => void navigate({to: {id: ROUTE_ID.DASHBOARD}})}>Other exit</button>;
}

/** As the app does: the screen closes when the route changes. */
function OnFacilityRoute() {
  const {route} = useRouter();
  return route.id === ROUTE_ID.FACILITY ? <FacilityInfoScreen user={USER} /> : <p>Elsewhere</p>;
}

async function changeTimeZone(name: RegExp) {
  await userEvent.click((await screen.findAllByRole('combobox'))[0]);
  await userEvent.click(await screen.findByRole('option', {name}));
}

function renderScreen(plan: ReportingPlan, completed = false, extra?: ReactNode, history = createMemoryHistory('/onboarding/facility')) {
  const client = new MockApiClient();
  vi.spyOn(client, 'getReportingPlan').mockResolvedValue(plan);
  vi.spyOn(client, 'getOnboardingTasks').mockResolvedValue([{key: 'Facility', status: completed ? 'Complete' : 'Ready'}]);
  if (completed) {
    vi.spyOn(client, 'getOnboardingTask').mockResolvedValue({
      key: 'Facility',
      status: 'Complete',
      rowVersion: null,
      values: {timeZone: 'America/New_York', reportingPlanAcknowledged: true},
      evidence: {}
    });
    vi.spyOn(client, 'saveOnboardingTask').mockResolvedValue({rowVersion: 'v2', tasks: [{key: 'Facility', status: 'InProgress'}]});
  }
  const queryClient = new QueryClient({defaultOptions: {queries: {retry: false}}});
  render(
    <QueryClientProvider client={queryClient}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <RouterProvider baseUrl={ROOT_BASE_URL} history={history} user={USER}>
            <HelpProvider>
              <TaskFooterProvider>
                <OnFacilityRoute />
                <TaskFooterHost />
                {extra}
              </TaskFooterProvider>
            </HelpProvider>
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
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
  });

  it('lays the screen out as the design does, with only what the design shows', async () => {
    renderScreen(PLAN);

    expect(await screen.findByRole('heading', {name: 'Facility Details', level: 1})).toBeTruthy();
    expect(screen.getByText('Confirm your facility and the time zone NHSN uses for it.')).toBeTruthy();
    expect(screen.getByText('XYZ Facility')).toBeTruthy();
    expect(screen.getByText('You')).toBeTruthy();
    expect(screen.getByRole('heading', {name: 'Facility'})).toBeTruthy();
    expect(screen.getByRole('heading', {name: 'Your reporting plan'})).toBeTruthy();
    expect(screen.queryByText('Recommended support')).toBeNull();

    const table = await screen.findByRole('table');
    expect(within(table).getAllByRole('columnheader').map(header => header.textContent)).toEqual(['Month', 'Module', 'Measure']);
    expect(within(table).getAllByRole('row')).toHaveLength(3);
    expect(within(table).getByText('Sep 2026')).toBeTruthy();
    expect(within(table).getByText('ACH Daily')).toBeTruthy();

    expect(screen.getByRole('button', {name: 'Approve reporting plan'})).toBeTruthy();
    expect(screen.getByRole('button', {name: 'What do I do if the plan is inaccurate?'})).toBeTruthy();
    expect(screen.queryByText('EHR System:')).toBeNull();
    expect(screen.queryByText(/Confirm Your Digital Measure Reporting Plan/)).toBeNull();
    expect(screen.queryByRole('checkbox')).toBeNull();
  });

  it('opens the inaccurate-plan help and approves the plan', async () => {
    renderScreen(PLAN);
    await userEvent.click(await screen.findByRole('button', {name: 'What do I do if the plan is inaccurate?'}));
    expect(await screen.findByText('Correct the plan in the NHSN application. Nothing here changes it.')).toBeTruthy();
    await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', {name: 'Close'}));

    await userEvent.click(screen.getByRole('button', {name: 'Approve reporting plan'}));
    expect(await screen.findByText('Reporting plan approved')).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Withdraw approval'})).toBeTruthy();
    expect(screen.getByText(/This counts as item 4 when you finish onboarding\./)).toBeTruthy();
  });

  it('opens the experts dialog from the link, and More in Help leaves it for the help panel', async () => {
    renderScreen(PLAN);
    await userEvent.click(await screen.findByText('What finishes this task'));
    await userEvent.click(screen.getByRole('button', {name: /How to identify and work with your experts/}));

    const dialog = await screen.findByRole('dialog', {name: 'How to identify and work with your experts'});
    expect(within(dialog).getByText('IT/EHR technical staff')).toBeTruthy();
    expect(within(dialog).getByText('EHR mapping analyst')).toBeTruthy();
    expect(within(dialog).getByText('Clinical or data quality analyst')).toBeTruthy();

    await userEvent.click(within(dialog).getByRole('button', {name: 'More in Help'}));
    expect((await screen.findAllByRole('dialog', {name: 'Help'})).length).toBeGreaterThan(0);
    expect(screen.queryByRole('dialog', {name: 'How to identify and work with your experts'})).toBeNull();

    await userEvent.click(within(screen.getAllByRole('dialog', {name: 'Help'})[0]).getAllByRole('button', {name: 'Close'})[0]);
    await waitFor(() => expect(screen.queryAllByRole('dialog', {name: 'Help'})).toHaveLength(0));
  });

  it('closes the experts dialog with Got it', async () => {
    renderScreen(PLAN);
    await userEvent.click(await screen.findByText('What finishes this task'));
    await userEvent.click(screen.getByRole('button', {name: /How to identify and work with your experts/}));
    await userEvent.click(await screen.findByRole('button', {name: 'Got it'}));
    expect(screen.queryByRole('dialog', {name: 'How to identify and work with your experts'})).toBeNull();
  });

  it('holds Next back until the task is complete', async () => {
    renderScreen(PLAN);
    const next = await screen.findByRole('button', {name: /Next: Set Up Server Connection/});
    expect((next as HTMLButtonElement).disabled || next.getAttribute('aria-disabled') === 'true').toBe(true);
  });

  it('shows no edit alert while a completed task is untouched', async () => {
    renderScreen(PLAN, true);
    await screen.findByText('Task complete');
    expect(screen.queryByText('You’re editing a completed task')).toBeNull();
    expect(document.querySelector('.nhsn-link__ds-chip')!.textContent).toBe('Complete');
  });

  it('warns that a completed task is being edited, lists what locks, and undoes the edit', async () => {
    renderScreen(PLAN, true);
    await screen.findByText('Task complete');
    await changeTimeZone(/America\/Chicago/);

    expect(await screen.findByText('You’re editing a completed task')).toBeTruthy();
    expect(screen.getByText(/No other task is affected\./)).toBeTruthy();
    expect(document.querySelector('.nhsn-link__ds-chip')!.textContent).toBe('Editing');

    await userEvent.click(screen.getByRole('button', {name: 'Undo my changes'}));
    await waitFor(() => expect(screen.queryByText('You’re editing a completed task')).toBeNull());
    expect(await screen.findByText('Changes undone. Everything is as it was.')).toBeTruthy();
    expect(document.querySelector('.nhsn-link__ds-chip')!.textContent).toBe('Complete');
  });

  it('asks to save or discard when leaving a completed task that was edited', async () => {
    renderScreen(PLAN, true);
    await screen.findByText('Task complete');
    await changeTimeZone(/America\/Chicago/);
    await userEvent.click(screen.getByRole('button', {name: 'Previous'}));

    const dialog = await screen.findByRole('dialog', {name: 'Save changes to Facility Details?'});
    expect(within(dialog).getByText(/You changed a task that was complete/)).toBeTruthy();
    expect(within(dialog).getByText('No other task is affected.')).toBeTruthy();

    await userEvent.click(within(dialog).getByRole('button', {name: 'Keep editing'}));
    await waitFor(() => expect(screen.queryByRole('dialog', {name: 'Save changes to Facility Details?'})).toBeNull());
    expect(screen.getByText('You’re editing a completed task')).toBeTruthy();
  });

  it('asks on any way out, and keeping on editing gives focus back', async () => {
    renderScreen(PLAN, true, <OtherExit />);
    await screen.findByText('Task complete');
    await changeTimeZone(/America\/Chicago/);
    const exit = screen.getByRole('button', {name: 'Other exit'});

    for (let attempt = 0; attempt < 2; attempt++) {
      await userEvent.click(exit);
      const dialog = await screen.findByRole('dialog', {name: 'Save changes to Facility Details?'});
      await userEvent.click(within(dialog).getByRole('button', {name: 'Keep editing'}));
      await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
      expect(document.activeElement).toBe(exit);
    }
  });

  it('lets browser Back leave from under the question, without stranding the router', async () => {
    const history = createMemoryHistory('/onboarding');
    history.push('/onboarding/facility');
    renderScreen(PLAN, true, <OtherExit />, history);
    await screen.findByText('Task complete');
    await changeTimeZone(/America\/Chicago/);
    await userEvent.click(screen.getByRole('button', {name: 'Other exit'}));
    await screen.findByRole('dialog', {name: 'Save changes to Facility Details?'});

    act(() => history.go(-1));
    expect(await screen.findByText('Elsewhere')).toBeTruthy();

    act(() => history.go(1));
    expect(await screen.findByRole('heading', {name: 'Facility Details', level: 1})).toBeTruthy();
  });

  it('saves the edit and leaves, saying it was saved', async () => {
    renderScreen(PLAN, true);
    await screen.findByText('Task complete');
    await changeTimeZone(/America\/Chicago/);
    await userEvent.click(screen.getByRole('button', {name: 'Previous'}));
    await userEvent.click(await screen.findByRole('button', {name: 'Save changes'}));

    expect(await screen.findByText('Facility Details saved.')).toBeTruthy();
    await waitFor(() => expect(screen.queryByRole('dialog', {name: 'Save changes to Facility Details?'})).toBeNull());
  });

  it('discards the edit and leaves', async () => {
    renderScreen(PLAN, true);
    await screen.findByText('Task complete');
    await changeTimeZone(/America\/Chicago/);
    await userEvent.click(screen.getByRole('button', {name: 'Previous'}));
    await userEvent.click(await screen.findByRole('button', {name: 'Discard changes'}));

    expect(await screen.findByText('Changes discarded.')).toBeTruthy();
    await waitFor(() => expect(screen.queryByRole('dialog', {name: 'Save changes to Facility Details?'})).toBeNull());
  });

  it('says what is left in the footer, and does not claim the task is done', async () => {
    renderScreen(PLAN);
    expect(await screen.findByText(/required items? left/)).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Show me'})).toBeTruthy();
    expect(screen.queryByText('Task complete')).toBeNull();
    expect(screen.queryByText('Complete')).toBeNull();
  });

  it('shows the task status as a chip beside the title, not Complete while items are left', async () => {
    renderScreen(PLAN);
    await screen.findByRole('heading', {name: 'Facility Details', level: 1});
    const badge = document.querySelector('.nhsn-link__ds-chip');
    expect(badge).not.toBeNull();
    expect(badge!.textContent).toMatch(/Ready|In Progress/);
    expect(badge!.classList.contains('nhsn-link__ds-chip--success')).toBe(false);
  });

  it('moves focus to the first missing item with Show me', async () => {
    renderScreen(PLAN);
    await userEvent.click(await screen.findByRole('button', {name: 'Show me'}));
    expect(document.activeElement).not.toBe(document.body);
  });

  it('says the plan is not available, and locks the approval, in a production build', async () => {
    vi.stubEnv('NODE_ENV', 'production');
    renderScreen({rows: []});
    expect(await screen.findByText('Your reporting plan isn’t available yet')).toBeTruthy();
    expect((screen.getByRole('button', {name: 'Approve reporting plan'}) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.queryByRole('grid')).toBeNull();
    vi.unstubAllEnvs();
  });

  it('shows a sample plan, which can be approved, when the BFF returns no rows', async () => {
    renderScreen({rows: []});
    expect(await screen.findByText('Preview of your reporting plan')).toBeTruthy();
    expect(await screen.findByRole('table')).toBeTruthy();
    expect((screen.getByRole('button', {name: 'Approve reporting plan'}) as HTMLButtonElement).disabled).toBe(false);
  });
});
