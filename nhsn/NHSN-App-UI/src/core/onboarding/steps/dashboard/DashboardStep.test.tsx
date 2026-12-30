import {render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import type {OnboardingTaskKey, OnboardingTaskState, TaskDisplayStatus, UserInfoResponse} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {ROUTE_ID} from '../../../routing/constants';
import {DashboardStep} from './DashboardStep';

const stub = vi.hoisted(() => ({
  navigate: vi.fn(),
  notifyInfo: vi.fn(),
  notifyError: vi.fn(),
  openHelp: vi.fn(),
  getWorksheet: vi.fn(),
  saveBlob: vi.fn(),
  refetch: vi.fn(),
  query: {} as {data?: unknown; isError: boolean; isFetching: boolean},
  summaries: new Map<string, {key: string; values?: Record<string, unknown>}>()
}));

vi.mock('../../../routing/RouterProvider', () => ({useRouter: () => ({navigate: stub.navigate})}));
vi.mock('../../../notifications/NotificationProvider', () => ({
  useNotifications: () => ({notifyInfo: stub.notifyInfo, notifyError: stub.notifyError})
}));
vi.mock('../../../help', async importOriginal => ({
  ...(await importOriginal<typeof import('../../../help')>()),
  useHelp: () => ({open: stub.openHelp, close: vi.fn()})
}));
vi.mock('../../../api/ApiClientContext', () => ({
  useApiClient: () => ({getWorksheet: stub.getWorksheet})
}));
vi.mock('../../../shared/saveBlob', () => ({saveBlob: stub.saveBlob}));
vi.mock('../../useOnboardingTasks', () => ({useOnboardingTasks: () => ({...stub.query, refetch: stub.refetch})}));
vi.mock('./useTaskSummaries', () => ({useTaskSummaries: () => stub.summaries}));
vi.mock('../../header/OnboardingHeader', () => ({OnboardingHeader: () => null}));
vi.mock('./DashboardEhrGate', () => ({DashboardEhrGate: () => <section aria-label="EHR gate" />}));

const USER: UserInfoResponse = {
  accessState: 'Allowed',
  email: 'admin@example.invalid',
  name: 'Facility Admin',
  isFacilityAdmin: true,
  isOnboarded: false,
  hasFacility: true,
  groups: [],
  availableNavigation: [],
  vendor: 'Epic'
};

const ALL_KEYS: OnboardingTaskKey[] = ['Facility', 'Server', 'Hsloc', 'Encounter', 'Poi', 'Identity', 'Mrn', 'Test', 'Status'];

function states(statuses: Partial<Record<OnboardingTaskKey, TaskDisplayStatus>>, extra: Partial<OnboardingTaskState> = {}): OnboardingTaskState[] {
  return ALL_KEYS.map(key => ({key, status: statuses[key] ?? 'Ready', ...(extra.key === key ? extra : {})}));
}

function loaded(data: OnboardingTaskState[]) {
  stub.query = {data, isError: false, isFetching: false};
}

const STEP_1_DONE = {Facility: 'Complete', Server: 'Complete'} as const;

describe('DashboardStep', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  beforeEach(() => {
    stub.navigate.mockClear();
    stub.notifyInfo.mockClear();
    stub.notifyError.mockClear();
    stub.openHelp.mockClear();
    stub.getWorksheet.mockReset();
    stub.saveBlob.mockClear();
    stub.refetch.mockClear();
    stub.summaries = new Map();
    loaded(states({Facility: 'InProgress'}));
  });

  it('introduces the three steps, each card with its title, ordering note and tasks as an ordered list', () => {
    render(<DashboardStep user={USER} />);

    expect(screen.getByRole('heading', {level: 1, name: 'Onboarding Dashboard'})).toBeTruthy();
    expect(screen.getByText('Three steps. Step 1 in order, Step 2 in any order, then Step 3. Your progress saves as you go.')).toBeTruthy();
    const step1 = screen.getByRole('article', {name: 'Facility Details and Connections'});
    const step2 = screen.getByRole('article', {name: 'Mapping and Configuration'});
    expect(screen.getByRole('article', {name: 'Test and Validate'})).toBeTruthy();
    expect(within(step1).getByText('Complete in the listed order.')).toBeTruthy();
    expect(within(step2).getByText('Complete in any order.')).toBeTruthy();
    expect(within(step2).getByRole('list', {name: 'Mapping and Configuration'}).tagName).toBe('OL');
    expect(within(step2).getAllByRole('listitem')).toHaveLength(5);
  });

  it('shows the summary of each open task under its name', () => {
    loaded(states({Facility: 'Complete', Server: 'InProgress'}));
    stub.summaries = new Map([
      ['facility', {key: 'dashboard.summary.facilityVendor', values: {vendor: 'Epic', zone: 'Central Time'}}],
      ['server', {key: 'dashboard.summary.serverTested', values: {date: new Date('2026-12-01T12:00:00Z')}}]
    ]);
    render(<DashboardStep user={USER} />);

    const step1 = screen.getByRole('article', {name: 'Facility Details and Connections'});
    expect(within(step1).getByText('Epic, Central Time')).toBeTruthy();
    expect(within(step1).getByText(/^Test passed .*2026$/)).toBeTruthy();
  });

  it('downloads the full worksheet, and says when it fails', async () => {
    const worksheet = new Blob(['xlsx']);
    stub.getWorksheet.mockResolvedValueOnce(worksheet).mockRejectedValueOnce(new Error('down'));
    render(<DashboardStep user={USER} />);

    const band = screen.getByRole('region', {name: 'Instructions and Technical Worksheets'});
    await userEvent.click(within(band).getByRole('button', {name: 'Download'}));
    expect(stub.getWorksheet).toHaveBeenCalledWith('full', i18n.language);
    expect(stub.saveBlob).toHaveBeenCalledWith(worksheet, 'full_worksheet.xlsx');

    await userEvent.click(within(band).getByRole('button', {name: 'Download'}));
    expect(stub.notifyError).toHaveBeenCalledWith('The onboarding packet couldn’t be downloaded. Try again.');
  });

  it('says Upload is not available yet, and has no Instructions button', () => {
    render(<DashboardStep user={USER} />);

    const band = screen.getByRole('region', {name: 'Technical Worksheets'});
    const note = within(band).getByText('This isn’t available in the app yet.');
    const upload = within(band).getByRole('button', {name: 'Upload completed worksheets'}) as HTMLButtonElement;
    expect(upload.disabled).toBe(true);
    expect(upload.getAttribute('aria-describedby')).toBe(note.id);
    expect(within(band).queryByRole('button', {name: 'Instructions'})).toBeNull();
  });

  it('says nothing about the EHR system once one is chosen', () => {
    render(<DashboardStep user={USER} />);

    const band = screen.getByRole('region', {name: 'Technical Worksheets'});
    expect(within(band).queryByText(/Select your EHR system/)).toBeNull();
    expect((within(band).getByRole('button', {name: 'Download'}) as HTMLButtonElement).disabled).toBe(false);
  });

  it('counts the complete tasks out of nine', () => {
    loaded(states({...STEP_1_DONE, Hsloc: 'Complete', Encounter: 'Complete', Poi: 'Complete', Identity: 'Complete', Mrn: 'Complete', Test: 'Complete'}));
    render(<DashboardStep user={USER} />);
    expect(screen.getByText((_, element) => element?.tagName === 'P' && element.textContent === '8/9 tasks complete')).toBeTruthy();
  });

  it('leaves the task count out until a task is complete', () => {
    loaded(states({Facility: 'InProgress'}));
    render(<DashboardStep user={USER} />);
    expect(screen.queryByText(/tasks complete/)).toBeNull();
  });

  it('names each task link with its state, and opens an available task', async () => {
    loaded(states({...STEP_1_DONE, Hsloc: 'InProgress', Encounter: 'NeedsAttention'}));
    render(<DashboardStep user={USER} />);

    expect(screen.getByRole('button', {name: 'Facility Details, Complete'})).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Map Encounter Codes, Needs attention'})).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Test FHIR Reports, Locked'})).toBeTruthy();
    await userEvent.setup().click(screen.getByRole('button', {name: 'Map Location Codes (HSLOC), In progress'}));
    expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.HSLOC}});
  });

  it('makes every Step 2 task Ready once both Step 1 tasks are complete', () => {
    loaded(states(STEP_1_DONE));
    render(<DashboardStep user={USER} />);
    const step2 = screen.getByRole('article', {name: 'Mapping and Configuration'});
    const names = within(step2).getAllByRole('button').map(button => button.getAttribute('aria-label'));
    expect(names.every(name => name?.endsWith(', Ready'))).toBe(true);
  });

  it('says what an unavailable task requires, names it when selected and does not open it', async () => {
    render(<DashboardStep user={USER} />);

    expect(screen.getByText('Opens when Facility Details is complete')).toBeTruthy();
    await userEvent.setup().click(screen.getByRole('button', {name: 'Set Up Server Connection, Locked'}));
    expect(stub.notifyInfo).toHaveBeenCalledWith('Opens when Facility Details is complete');
    expect(stub.navigate).not.toHaveBeenCalled();
  });

  it('badges a locked step with what opens it, in place of each task\'s line, and lists the experts each task needs', () => {
    render(<DashboardStep user={USER} />);
    const step2 = screen.getByRole('article', {name: 'Mapping and Configuration'});
    expect(within(step2).getByText('Locked')).toBeTruthy();
    expect(within(step2).getByText('Opens when Step 1 is complete')).toBeTruthy();
    expect(within(step2).queryByText('Opens when Step 1 is complete', {selector: '.nhsn-link__ds-step-card-detail'})).toBeNull();
    expect(within(step2).getAllByText('Needs EHR mapping analyst').length).toBeGreaterThan(0);
  });

  it('says which change a re-check comes from until the task is complete again', () => {
    loaded(states({...STEP_1_DONE, Hsloc: 'Recheck'}, {key: 'Hsloc', recheckReason: 'Server'}));
    const {unmount} = render(<DashboardStep user={USER} />);
    expect(screen.getByText('Re-check: Set Up Server Connection changed')).toBeTruthy();
    unmount();

    loaded(states({...STEP_1_DONE, Hsloc: 'Complete'}));
    render(<DashboardStep user={USER} />);
    expect(screen.queryByText(/^Re-check:/)).toBeNull();
  });

  it('offers to pick up a task in progress, or else names the next Ready task', async () => {
    loaded(states({...STEP_1_DONE, Mrn: 'InProgress'}));
    const {unmount} = render(<DashboardStep user={USER} />);
    const next = screen.getByRole('region', {name: 'Next'});
    expect(within(next).getByText('Pick up where you left off: Map MRN Rules.')).toBeTruthy();
    await userEvent.setup().click(within(next).getByRole('button', {name: 'Continue'}));
    expect(stub.notifyInfo).toHaveBeenCalledWith('This isn’t available in the app yet.');
    unmount();

    loaded(states(STEP_1_DONE));
    render(<DashboardStep user={USER} />);
    expect(within(screen.getByRole('region', {name: 'Next'})).getByText('Map Location Codes (HSLOC). Map each care area in your EHR to a CDC location code (HSLOC).')).toBeTruthy();
  });

  it('says why the next task needs attention, naming the change behind a re-check', () => {
    loaded(states({Facility: 'Complete', Server: 'NeedsAttention'}));
    const {unmount} = render(<DashboardStep user={USER} />);
    expect(within(screen.getByRole('region', {name: 'Next'})).getByText('Set Up Server Connection: needs attention.')).toBeTruthy();
    unmount();

    loaded(states({...STEP_1_DONE, Hsloc: 'Recheck'}, {key: 'Hsloc', recheckReason: 'Server'}));
    render(<DashboardStep user={USER} />);
    expect(
      within(screen.getByRole('region', {name: 'Next'})).getByText('Map Location Codes (HSLOC) needs a re-check: Set Up Server Connection changed.')
    ).toBeTruthy();
  });

  it('replaces the Next panel with the completion banner once every task is complete', () => {
    loaded(ALL_KEYS.map(key => ({key, status: 'Complete'})));
    render(<DashboardStep user={USER} />);

    expect(screen.queryByRole('region', {name: 'Next'})).toBeNull();
    expect(screen.getByText('Onboarding complete')).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Track Progress'})).toBeTruthy();
  });

  it('asks for the EHR system first when none is chosen, in place of the progress and the Next panel', () => {
    loaded(states({}));
    render(<DashboardStep user={{...USER, vendor: undefined}} />);
    expect(screen.getByRole('region', {name: 'EHR gate'})).toBeTruthy();
    expect(screen.queryByText(/tasks complete/)).toBeNull();
    expect(screen.queryByRole('heading', {name: 'Next'})).toBeNull();
  });

  it('outlines Step 1 with Facility Details ready but not openable until the EHR system is chosen', () => {
    loaded(states({}));
    render(<DashboardStep user={{...USER, vendor: undefined}} />);
    expect(screen.getByRole('article', {name: 'Facility Details and Connections'}).className).toContain('nhsn-link__ds-step-card--current');
    expect(screen.getByText('Facility Details')).toBeTruthy();
    expect(screen.queryByRole('button', {name: /^Facility Details/})).toBeNull();
    expect(stub.navigate).not.toHaveBeenCalled();
  });

  it('keeps the EHR question on screen after one is chosen, until the user moves on', () => {
    loaded(states({}));
    const {rerender} = render(<DashboardStep user={{...USER, vendor: undefined}} />);
    rerender(<DashboardStep user={USER} />);
    expect(screen.getByRole('region', {name: 'EHR gate'})).toBeTruthy();
    expect(screen.queryByRole('heading', {name: 'Next'})).toBeNull();
  });

  it('keeps the worksheet download and upload locked until setup starts', async () => {
    loaded(states({}));
    render(<DashboardStep user={{...USER, vendor: undefined}} />);
    const band = screen.getByRole('region', {name: 'Instructions and Technical Worksheets'});
    for (const name of ['Download', 'Upload completed worksheets']) {
      const button = within(band).getByRole('button', {name}) as HTMLButtonElement;
      expect(button.disabled).toBe(true);
      expect(document.getElementById(button.getAttribute('aria-describedby') ?? '')?.textContent).toBe('Select your EHR system and start setup to download or upload worksheets.');
    }
    await userEvent.click(within(band).getByRole('button', {name: 'Download'}));
    expect(stub.getWorksheet).not.toHaveBeenCalled();
  });

  it('does not ask for the EHR system once one is chosen', () => {
    render(<DashboardStep user={USER} />);
    expect(screen.queryByRole('region', {name: 'EHR gate'})).toBeNull();
  });

  it('shows the expert and status legends', () => {
    render(<DashboardStep user={USER} />);

    const statuses = screen.getByRole('list', {name: 'Task status'});
    expect(within(statuses).getAllByRole('listitem').map(item => item.textContent)).toEqual([
      'Ready',
      'In progress',
      'Errors to fix',
      'Needs attention',
      'Complete',
      'Locked'
    ]);
    expect(within(screen.getByRole('list', {name: 'Recommended support'})).getAllByRole('listitem')).toHaveLength(3);
  });

  it('opens a short explanation from each info button, and the Help panel only from More in Help', async () => {
    const user = userEvent.setup();
    render(<DashboardStep user={USER} />);

    for (const name of ['Learn more: Who can help', 'Learn more: How it works']) {
      const tip = screen.getByText(name, {selector: '[role="tooltip"]'});
      expect(tip.hidden).toBe(true);
      await user.hover(screen.getByRole('button', {name}));
      expect(tip.hidden).toBe(false);
      await user.unhover(screen.getByRole('button', {name}));
    }
    await user.click(screen.getByRole('button', {name: 'Learn more: Who can help'}));
    expect(screen.getByRole('dialog', {name: 'How to identify and work with your experts'})).toBeTruthy();
    expect(stub.openHelp).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', {name: 'More in Help'}));
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(stub.openHelp).toHaveBeenCalledTimes(1);
    expect(stub.openHelp).toHaveBeenCalledWith();

    await user.click(screen.getByRole('button', {name: 'Learn more: How it works'}));
    expect(screen.getByRole('dialog', {name: 'Sharing and Uploading Worksheets'})).toBeTruthy();
    await user.click(screen.getByRole('button', {name: 'Got it'}));
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('shows a skeleton with no tasks to open while progress loads', () => {
    stub.query = {data: undefined, isError: false, isFetching: true};
    render(<DashboardStep user={USER} />);

    expect(screen.getByRole('status').textContent).toBe('Loading your progress…');
    expect(screen.queryByRole('article')).toBeNull();
  });

  it('says progress could not be loaded and retries', async () => {
    stub.query = {data: undefined, isError: true, isFetching: false};
    render(<DashboardStep user={USER} />);

    expect(screen.getByRole('alert').textContent).toContain('We couldn’t load your progress');
    expect(screen.queryByRole('article')).toBeNull();
    await userEvent.setup().click(screen.getByRole('button', {name: 'Retry'}));
    expect(stub.refetch).toHaveBeenCalledTimes(1);
  });
});
