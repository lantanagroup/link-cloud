import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, onTestFinished, vi} from 'vitest';
import type {OnboardingTaskDetail, OnboardingTaskKey, OnboardingTaskState, TaskDisplayStatus, UserInfoResponse} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {ROUTE_ID} from '../../../routing/constants';
import type {TaskDetailsState} from '../../types';
import {SummaryStep} from './SummaryStep';

const stub = vi.hoisted(() => ({
  navigate: vi.fn(),
  openTask: vi.fn(),
  openHelp: vi.fn(),
  refetch: vi.fn(),
  retryDetail: vi.fn(),
  listReports: vi.fn(),
  query: {} as {data?: unknown; isError: boolean; isFetching: boolean},
  details: {} as TaskDetailsState
}));

vi.mock('../../../routing/RouterProvider', () => ({useRouter: () => ({navigate: stub.navigate})}));
vi.mock('../../../help', async importOriginal => ({
  ...(await importOriginal<typeof import('../../../help')>()),
  useHelp: () => ({open: stub.openHelp, close: vi.fn()})
}));
vi.mock('../../../api/ApiClientContext', () => ({
  useApiClient: () => ({getTimezones: () => Promise.resolve([]), listReports: stub.listReports})
}));
vi.mock('../../useOnboardingTasks', () => ({useOnboardingTasks: () => ({...stub.query, refetch: stub.refetch})}));
vi.mock('../../useOnboardingTaskDetails', () => ({useOnboardingTaskDetails: () => stub.details}));
vi.mock('../../useOpenTask', () => ({useOpenTask: () => stub.openTask}));

const USER: UserInfoResponse = {
  accessState: 'Allowed',
  email: 'admin@example.invalid',
  name: 'Facility Admin',
  isFacilityAdmin: true,
  isOnboarded: false,
  hasFacility: true,
  groups: [],
  availableNavigation: [],
  facilityName: 'Test Facility',
  vendor: 'Epic'
};

const ALL_KEYS: OnboardingTaskKey[] = ['Facility', 'Server', 'Hsloc', 'Encounter', 'Poi', 'Identity', 'Mrn', 'Test', 'Status'];

function loaded(statuses: Partial<Record<OnboardingTaskKey, TaskDisplayStatus>>) {
  const data: OnboardingTaskState[] = ALL_KEYS.map(key => ({key, status: statuses[key] ?? 'Ready'}));
  stub.query = {data, isError: false, isFetching: false};
}

const STEP_1_AND_2_COMPLETE: Partial<Record<OnboardingTaskKey, TaskDisplayStatus>> = {
  Facility: 'Complete',
  Server: 'Complete',
  Hsloc: 'Complete',
  Encounter: 'Complete',
  Poi: 'Complete',
  Identity: 'Complete',
  Mrn: 'Complete'
};

const FACILITY_DETAIL: OnboardingTaskDetail = {key: 'Facility', status: 'Complete', rowVersion: '1', values: {timeZone: 'America/New_York'}, evidence: {}};

function detailsState(state: Partial<Omit<TaskDetailsState, 'retry'>> = {}) {
  stub.details = {details: new Map([['Facility', FACILITY_DETAIL]]), loading: false, failed: false, ...state, retry: stub.retryDetail};
}

function renderStep() {
  const client = new QueryClient({defaultOptions: {queries: {retry: false}}});
  return render(
    <QueryClientProvider client={client}>
      <SummaryStep user={USER} />
    </QueryClientProvider>
  );
}

function card(name: string) {
  return screen.getByRole('region', {name});
}

describe('SummaryStep', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
    Element.prototype.scrollIntoView = vi.fn();
  });

  beforeEach(() => {
    vi.clearAllMocks();
    stub.listReports.mockResolvedValue({items: [], page: 1, pageSize: 50, totalCount: 0});
    detailsState();
    loaded({Facility: 'Complete'});
  });

  it('heads the page with its breadcrumb, the facility context and the counts', async () => {
    const user = userEvent.setup();
    renderStep();

    expect(screen.getByRole('heading', {level: 1, name: 'Configuration summary'})).toBeTruthy();
    expect(screen.getByText('Test Facility, Epic, America/New York.')).toBeTruthy();
    const stats = screen.getByText('/9 complete').closest('p');
    expect(stats?.textContent).toBe('1/9 complete1 not started7 locked');

    await user.click(within(screen.getByRole('navigation', {name: 'Breadcrumb'})).getByRole('button', {name: 'Home'}));
    expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.DASHBOARD}});
  });

  it('keeps Export disabled with its reason, and opens the worksheets help for the workbook', async () => {
    const user = userEvent.setup();
    renderStep();

    const exportButton = screen.getByRole('button', {name: 'Export summary (.xlsx)'});
    expect(exportButton).toHaveProperty('disabled', true);
    expect(document.getElementById(exportButton.getAttribute('aria-describedby') ?? '')?.textContent).toBe(
      'Exporting the summary isn’t available yet.'
    );

    await user.click(screen.getByRole('button', {name: 'Get workbook'}));
    expect(stub.openHelp).toHaveBeenCalledWith({view: 'worksheets'});
  });

  it('shows each open task’s answers with an Edit button, and why a locked task is closed', async () => {
    const user = userEvent.setup();
    renderStep();

    const facility = card('Facility Details');
    expect(within(facility).getByText('Complete')).toBeTruthy();
    expect(within(facility).getByText('Time zone').nextElementSibling?.textContent).toBe('America/New_York');
    expect(within(facility).queryByText('More than one facility with a different Org ID?')).toBeNull();
    await user.click(within(facility).getByRole('button', {name: 'Edit Facility Details'}));
    expect(stub.openTask).toHaveBeenCalledWith('facility');

    const hsloc = card('Map Location Codes (HSLOC)');
    expect(within(hsloc).getByText('Opens when Step 1 is complete.')).toBeTruthy();
    expect(within(hsloc).queryByRole('button')).toBeNull();

    const identity = card('Confirm Your Facility’s Identity');
    expect(within(identity).getByText('Opens when Step 1 is complete.')).toBeTruthy();
  });

  it.each([
    {systems: ['https://example.com'], titles: ['Encounter.type Code System: https://example.com']},
    {
      systems: ['https://example.com', 'https://example.org/a'],
      titles: ['Encounter.type Code System 1: https://example.com', 'Encounter.type Code System 2: https://example.org/a']
    }
  ])('shows each Encounter.type Code System URL as entered: $systems', ({systems, titles}) => {
    const interpolator = i18n.services.interpolator as unknown as {options: {interpolation: {escapeValue: boolean}}; reset: () => void};
    const setEscaping = (escapeValue: boolean) => {
      interpolator.options.interpolation.escapeValue = escapeValue;
      interpolator.reset();
    };
    setEscaping(true);
    onTestFinished(() => setEscaping(false));
    loaded(STEP_1_AND_2_COMPLETE);
    const mappings = systems.map(system => ({system, code: 'INPT', encounterType: '32485007'}));
    detailsState({details: new Map([['Encounter', {key: 'Encounter', status: 'Complete', rowVersion: '1', values: {mappings}, evidence: {}}]])});
    renderStep();

    const encounter = card(bundledOnboarding.dashboard.tasks.encounter);
    titles.forEach(title => expect(within(encounter).getByText(title)).toBeTruthy());
  });

  it('says a card’s answers are loading instead of showing them as not set', () => {
    detailsState({details: new Map(), loading: true});
    renderStep();

    const facility = card('Facility Details');
    expect(within(facility).getByText('Loading this task’s answers…')).toBeTruthy();
    expect(within(facility).queryByText('Not set')).toBeNull();
  });

  it('offers one retry above the cards when no task’s answers could be loaded', async () => {
    const user = userEvent.setup();
    detailsState({details: new Map(), failed: true});
    renderStep();

    expect(screen.getByRole('alert').textContent).toContain('Your task answers couldn’t be loaded.');
    const facility = card('Facility Details');
    expect(within(facility).getByText('This task’s answers couldn’t be loaded.')).toBeTruthy();
    expect(within(facility).queryByText('Time zone')).toBeNull();
    await user.click(screen.getByRole('button', {name: 'Try again'}));
    expect(stub.retryDetail).toHaveBeenCalled();
  });

  it('offers a retry on the card of a task whose answers Link could not return', async () => {
    const user = userEvent.setup();
    detailsState({details: new Map([['Facility', {...FACILITY_DETAIL, values: null}]])});
    renderStep();

    const facility = card('Facility Details');
    expect(within(facility).getByRole('alert').textContent).toContain('This task’s answers couldn’t be loaded.');
    expect(within(facility).queryByText('Time zone')).toBeNull();
    await user.click(within(facility).getByRole('button', {name: 'Try again'}));
    expect(stub.retryDetail).toHaveBeenCalled();
  });

  it('moves to a card from the section list, sending Status to the reports card', async () => {
    const user = userEvent.setup();
    renderStep();

    const nav = screen.getByRole('navigation', {name: 'Summary sections'});
    await user.click(within(nav).getByRole('button', {name: 'Confirm Your Facility’s Identity'}));
    expect(document.activeElement).toBe(card('Confirm Your Facility’s Identity'));

    await user.click(within(nav).getByRole('button', {name: 'FHIR Report Status'}));
    expect(document.activeElement).toBe(card('Test reports and results'));

    await user.click(within(nav).getByRole('button', {name: 'Facility Details'}));
    await user.click(within(nav).getByRole('button', {name: 'Test reports and results'}));
    expect(document.activeElement).toBe(card('Test reports and results'));
  });

  it('says no report exists yet without asking for reports while Test is locked', () => {
    renderStep();

    expect(within(card('Test reports and results')).getByText(/No report generated yet/)).toBeTruthy();
    expect(stub.listReports).not.toHaveBeenCalled();
  });

  it('says the reports are loading instead of saying none exist', () => {
    stub.listReports.mockReturnValue(new Promise(() => undefined));
    loaded(STEP_1_AND_2_COMPLETE);
    renderStep();

    const reports = card('Test reports and results');
    expect(within(reports).getByText('Loading test reports…')).toBeTruthy();
    expect(within(reports).queryByText(/No report generated yet/)).toBeNull();
  });

  it('shows a report period as its UTC calendar dates whatever the browser’s time zone', async () => {
    const zone = process.env.TZ;
    process.env.TZ = 'America/New_York';
    try {
      stub.listReports.mockResolvedValue({
        items: [
          {
            reportId: 'R-1',
            measures: ['NHSNdQMAcuteCareHospitalInitialPopulation'],
            patientCount: 3,
            startDate: '2026-01-01T00:00:00Z',
            endDate: '2026-01-31T23:59:59Z',
            createDate: '2026-02-01T12:00:00Z',
            status: 'Complete',
            measureMapping: []
          }
        ],
        page: 1,
        pageSize: 50,
        totalCount: 1
      });
      loaded(STEP_1_AND_2_COMPLETE);
      renderStep();

      expect(await within(card('Test reports and results')).findByText('Jan 1, 2026 – Jan 31, 2026')).toBeTruthy();
    } finally {
      process.env.TZ = zone;
    }
  });

  it('offers a retry when the task list fails to load', async () => {
    const user = userEvent.setup();
    stub.query = {isError: true, isFetching: false};
    renderStep();

    expect(screen.getByRole('alert').textContent).toContain('The configuration summary couldn’t be loaded.');
    await user.click(screen.getByRole('button', {name: 'Try again'}));
    expect(stub.refetch).toHaveBeenCalled();
  });
});
