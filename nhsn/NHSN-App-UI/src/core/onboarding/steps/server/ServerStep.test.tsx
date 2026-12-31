import {QueryClientProvider} from '@tanstack/react-query';
import {render, screen, waitFor, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {afterEach, beforeAll, beforeEach, describe, expect, it, onTestFinished, vi} from 'vitest';
import {mockDataHash, MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {ROUTE_ID} from '../../../routing/constants';
import type {ServerTaskValues, TaskDisplayStatus} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {CHIP_TONE, SERVER_TASK, TASK_STATUS} from '../../../shared/appConstants';
import {TASK_STATUS_CHIP} from '../../tasks/constants';
import {headerStatus} from '../../tasks/headerStatus';
import {ServerStep} from './ServerStep';
import {HttpError, HTTP_STATUS} from '../../../api/http';
import {LAG_DRAFT_KEY_PREFIX} from './constants';
import {TaskFooterHost, TaskFooterProvider} from '../../TaskFooterHost';
import {queryClientWithTasks} from '../../taskStatusTestKit';
import type {ServerStepProps} from './types';

const stub = vi.hoisted(() => ({navigate: vi.fn(), leaveGuard: vi.fn()}));

vi.mock('../../../routing/RouterProvider', () => ({
  useRouter: () => ({navigate: stub.navigate}),
  useLeaveGuard: stub.leaveGuard
}));

const READY: ServerTaskValues = {
  fhirServerBaseUrl: 'https://fhir.example.org/R4',
  maxConcurrentRequests: 5,
  authAcknowledged: true
};

type Evidence = ServerStepProps['task']['evidence'];

function task(
  values: ServerTaskValues = {},
  rowVersion: string | null = null,
  evidence: Evidence = {},
  status: TaskDisplayStatus = 'InProgress'
): ServerStepProps['task'] {
  return {key: SERVER_TASK, status, rowVersion, dataHash: mockDataHash(values), values, evidence};
}

function renderStep(
  values?: ServerTaskValues,
  rowVersion: string | null = null,
  client = new MockApiClient(),
  evidence?: Evidence,
  status?: TaskDisplayStatus
) {
  const onSaved = vi.fn();
  const onReload = vi.fn();
  const {unmount} = render(
    <QueryClientProvider client={queryClientWithTasks(['Facility'])}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <TaskFooterProvider>
            <ServerStep facilityId="FAC-1" task={task(values, rowVersion, evidence, status)} onSaved={onSaved} onReload={onReload} />
            <TaskFooterHost />
          </TaskFooterProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
  return {onSaved, onReload, unmount};
}

const PASSED = (isCurrent: boolean): Evidence => ({connectionTest: {success: true, testedOn: '2026-12-18T09:00:00Z', isCurrent}});

function holdNextTest(client: MockApiClient) {
  vi.spyOn(client, 'testServerConnection').mockImplementationOnce(
    (_rowVersion, signal) =>
      new Promise((_resolve, reject) => {
        signal?.addEventListener('abort', () => reject(new DOMException('cancelled', 'AbortError')));
      })
  );
}

describe('ServerStep', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  beforeEach(() => {
    stub.navigate.mockClear();
    stub.leaveGuard.mockClear();
    window.sessionStorage.clear();
    window.localStorage.clear();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('names the time zone saved on Facility Details in the pull window', async () => {
    const client = new MockApiClient();
    vi.spyOn(client, 'getOnboardingTask').mockResolvedValue({
      key: 'Facility',
      status: 'Complete',
      rowVersion: '1',
      values: {timeZone: 'America/Indiana/Vevay'},
      evidence: {}
    });
    // Escaping is on to catch "&#x2F;".
    const interpolator = i18n.services.interpolator as unknown as {escapeValue: boolean};
    interpolator.escapeValue = true;
    onTestFinished(() => {
      interpolator.escapeValue = false;
    });
    renderStep({...READY, minAcquisitionPullTime: '18:42', maxAcquisitionPullTime: '21:52'}, null, client);

    await waitFor(() => expect(screen.getByText(/America\/Indiana\/Vevay time\.$/)).toBeTruthy());
  });

  it('renders the three sections and holds the test until the required values are in', () => {
    renderStep();

    expect(screen.getByRole('heading', {level: 1, name: 'Set Up Server Connection'})).toBeTruthy();
    expect(screen.getByRole('heading', {level: 2, name: 'FHIR Server Information'})).toBeTruthy();
    expect(screen.getByRole('heading', {level: 2, name: 'Acquisition Settings'})).toBeTruthy();
    expect(screen.getByRole('heading', {level: 2, name: 'Test Connection'})).toBeTruthy();
    expect(screen.queryByRole('checkbox')).toBeNull();
    expect((screen.getByRole('button', {name: 'Test Connection'}) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.getByText(/^Complete \d+ required items to test\.$/)).toBeTruthy();
    expect(screen.getByText(/^\d+ required items left$/)).toBeTruthy();
    expect(screen.getByText('No window set: NHSNLink can pull data at any time of day.')).toBeTruthy();
  });

  it('registers its leave check, so navigating away from the page saves first', () => {
    renderStep();

    expect(stub.leaveGuard).toHaveBeenCalledWith(expect.any(Function), false);
  });

  it('shows a bad base URL only once the field is left', async () => {
    const user = userEvent.setup();
    renderStep();
    const url = screen.getByRole('textbox', {name: /FHIR Server Base URL/});

    await user.type(url, 'ftp://fhir');
    expect(screen.queryByText('Enter a full web address, for example https://fhir.example-hospital.test/R4.')).toBeNull();

    await user.tab();
    expect(screen.getByText('Enter a full web address, for example https://fhir.example-hospital.test/R4.')).toBeTruthy();
  });

  it('describes a pull window once both times are set in order', () => {
    renderStep({...READY, minAcquisitionPullTime: '01:00', maxAcquisitionPullTime: '05:00'});

    expect(screen.getByText((_, element) => element?.classList.contains('nhsn-link__server-readout') ?? false).textContent).toBe(
      'NHSNLink will pull data every day between 01:00 and 05:00, facility time.'
    );
  });

  it('shows every missing value on Show me', async () => {
    const user = userEvent.setup();
    renderStep();

    await user.click(screen.getByRole('button', {name: 'Show me'}));

    expect(screen.getByText('Enter the FHIR server base URL. It starts with https://.')).toBeTruthy();
    expect(screen.getByText('Enter how many requests NHSNLink may send at once.')).toBeTruthy();
    expect(screen.queryByText('This field is required.')).toBeNull();
  });

  it.each([
    ['http://fhir.example.org/R4', 'This address starts with http://. NHSNLink needs a secure address starting with https://.'],
    [
      'https://fhir.example.org/R4/metadata',
      'This points to a page inside the server. Remove everything from /Patient, /metadata or similar so it ends at the server root.'
    ]
  ])('explains why %j is not a usable base URL', async (address, message) => {
    const user = userEvent.setup();
    renderStep();

    await user.type(screen.getByRole('textbox', {name: /FHIR Server Base URL/}), address);
    await user.tab();

    expect(screen.getByText(message)).toBeTruthy();
  });

  it('asks for the Max pull time once the Min is set', async () => {
    const user = userEvent.setup();
    renderStep({...READY, minAcquisitionPullTime: '01:00'});

    await user.click(screen.getByRole('button', {name: 'Show me'}));
    expect(screen.getByText('You set a Min Acquisition Pull Time, so set the Max too.')).toBeTruthy();
  });

  it('says the pull window is out of order on the Max time', async () => {
    const user = userEvent.setup();
    renderStep({...READY, minAcquisitionPullTime: '05:00', maxAcquisitionPullTime: '01:00'});

    await user.click(screen.getByRole('button', {name: 'Show me'}));
    expect(screen.getByText('Min must be earlier than Max.')).toBeTruthy();
  });

  it('asks for a value in a cleared lag box and holds the test until it has one', async () => {
    const user = userEvent.setup();
    renderStep({...READY, lagDuration: 'PT30M'});
    const days = screen.getByRole('spinbutton', {name: 'Days'});

    await user.clear(days);
    await user.tab();

    expect(screen.getByText('Enter days. Use 0 for none.')).toBeTruthy();
    expect(screen.getByText('Complete 1 required item to test.')).toBeTruthy();
  });

  it('shows the allowed range in the Max Retries and Max Concurrent Requests tips', () => {
    renderStep(READY);

    expect(screen.getByText('How many times NHSNLink retries a request that fails. Whole number from 0 to 10.')).toBeTruthy();
    expect(screen.getByText('How many requests NHSNLink sends to your server at the same time. Whole number from 1 to 8.')).toBeTruthy();
  });

  it.each([
    [/^Max Concurrent Requests/, '-9', 'Enter a whole number from 1 to 8.'],
    [/^Max Concurrent Requests/, '9', 'Enter a whole number from 1 to 8.'],
    [/^Max Retries/, '-8', 'Enter a whole number from 0 to 10, or leave it blank.'],
    ['Days', '-5', 'Enter a whole number.'],
    ['Days', '60', 'Enter a whole number from 0 to 59.'],
    ['Hours', '-7', 'Enter a whole number from 0 to 23.'],
    ['Minutes', '-7', 'Enter a whole number from 0 to 59.']
  ])('keeps an out-of-range %s of %s and says what to enter', async (name, typed, message) => {
    const user = userEvent.setup();
    renderStep(READY);
    const box = screen.getByRole('spinbutton', {name}) as HTMLInputElement;

    await user.clear(box);
    await user.type(box, typed);
    await user.tab();

    expect(box.value).toBe(typed);
    expect(screen.getByText(message)).toBeTruthy();
  });

  it('shows every bad value and its message again when the screen is reopened', async () => {
    const user = userEvent.setup();
    const {unmount} = renderStep(READY);
    const bad: Array<[string | RegExp, string, string]> = [
      [/^Max Concurrent Requests/, '-2', 'Enter a whole number from 1 to 8.'],
      [/^Max Retries/, '-9', 'Enter a whole number from 0 to 10, or leave it blank.'],
      ['Days', '-5', 'Enter a whole number.'],
      ['Hours', '-7', 'Enter a whole number from 0 to 23.']
    ];
    for (const [name, typed] of bad) {
      await user.clear(screen.getByRole('spinbutton', {name}));
      await user.type(screen.getByRole('spinbutton', {name}), typed);
    }
    const url = screen.getByRole('textbox', {name: /FHIR Server Base URL/});
    await user.clear(url);
    await user.type(url, 'https:/ehr-test.nhsnlink.org/fhir/');
    await user.tab();
    unmount();

    renderStep(READY);

    expect(screen.getByText('Enter a full web address, for example https://fhir.example-hospital.test/R4.')).toBeTruthy();
    bad.forEach(([name, typed, message]) => {
      expect((screen.getByRole('spinbutton', {name}) as HTMLInputElement).value).toBe(typed);
      expect(screen.getByText(message)).toBeTruthy();
    });
  });

  it('says Needs attention beside the title when an edit breaks a completed task, and Editing when it does not', async () => {
    const user = userEvent.setup();
    renderStep(READY, 'v1', new MockApiClient(), PASSED(true), 'Complete');
    const header = within(screen.getByRole('heading', {level: 1}).closest('header') as HTMLElement);
    expect(header.getByText('Complete')).toBeTruthy();

    await user.type(screen.getByRole('spinbutton', {name: /retr/i}), '2');
    expect(header.getByText('Editing')).toBeTruthy();

    await user.type(screen.getByRole('spinbutton', {name: /retr/i}), '0');
    expect(header.getByText('Needs attention')).toBeTruthy();
    expect(header.queryByText('Editing')).toBeNull();

    await user.click(screen.getByRole('button', {name: 'Back to Home'}));
    expect(stub.navigate).not.toHaveBeenCalled();
    expect(screen.getByText('Enter a whole number from 0 to 10, or leave it blank.')).toBeTruthy();
    expect(screen.queryByText('Fix the highlighted fields to continue.')).toBeNull();
  });

  it('treats a bad lag box as an edit that breaks a completed task, and undoes it', async () => {
    const user = userEvent.setup();
    renderStep(READY, 'v1', new MockApiClient(), PASSED(true), 'Complete');
    const header = within(screen.getByRole('heading', {level: 1}).closest('header') as HTMLElement);
    const hours = screen.getByRole('spinbutton', {name: 'Hours'}) as HTMLInputElement;

    await user.clear(hours);
    await user.type(hours, '30');
    await user.tab();

    expect(header.getByText('Needs attention')).toBeTruthy();
    expect(screen.getByText('You’re editing a completed task')).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Undo my changes'}));

    expect(hours.value).toBe('0');
    expect(document.activeElement).toBe(hours);
    expect(header.getByText('Complete')).toBeTruthy();
    expect(screen.queryByText('You’re editing a completed task')).toBeNull();
  });

  it('offers to reload after a conflict, and drops the half-typed lag when it does', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    vi.spyOn(client, 'saveOnboardingTask').mockRejectedValue(
      new HttpError(HTTP_STATUS.preconditionFailed, 'https://bff/onboarding/tasks/server', undefined)
    );
    const {onReload} = renderStep(READY, 'v1', client);
    await user.type(screen.getByRole('spinbutton', {name: /retr/i}), '2');
    const reload = await screen.findByRole('button', {name: 'Reload task'}, {timeout: 4000});
    expect(within(screen.getByRole('alert')).getByText(/Your change was not saved\./)).toBeTruthy();
    const hours = screen.getByRole('spinbutton', {name: 'Hours'});
    expect(hours.closest('[inert]')).toBeTruthy();
    expect(reload.closest('[inert]')).toBeNull();
    expect(screen.getByRole('contentinfo').closest('[inert]')).toBeTruthy();
    // jsdom does not enforce `inert`, so typing still reaches the lag draft.
    await user.clear(hours);
    await user.type(hours, '30');

    await user.click(reload);

    expect(onReload).toHaveBeenCalledOnce();
    await waitFor(() => expect(window.sessionStorage.getItem(`${LAG_DRAFT_KEY_PREFIX}FAC-1`)).toBe('{}'));
  });

  it('drops the editing banner once a conflict stops the save', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    vi.spyOn(client, 'saveOnboardingTask').mockRejectedValue(
      new HttpError(HTTP_STATUS.preconditionFailed, 'https://bff/onboarding/tasks/server', undefined)
    );
    renderStep(READY, 'v1', client, PASSED(true), 'Complete');
    await user.type(screen.getByRole('spinbutton', {name: /retr/i}), '2');
    expect(screen.getByText('You’re editing a completed task')).toBeTruthy();

    await screen.findByRole('button', {name: 'Reload task'}, {timeout: 4000});

    expect(screen.queryByText('You’re editing a completed task')).toBeNull();
  });

  it('says the changes could not be saved when that is what stops the user leaving', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    vi.spyOn(client, 'saveOnboardingTask').mockRejectedValue(new Error('offline'));
    renderStep(READY, null, client);
    await user.type(screen.getByRole('spinbutton', {name: /retr/i}), '2');

    await user.click(screen.getByRole('button', {name: 'Previous'}));

    expect(await screen.findByText('Couldn’t save your changes')).toBeTruthy();
    expect(stub.navigate).not.toHaveBeenCalled();
  });

  it('warns once the lag has been visited and adds up to zero', async () => {
    const user = userEvent.setup();
    renderStep(READY);
    expect(screen.queryByText('A lag of zero may pull data before it is complete.')).toBeNull();

    await user.click(screen.getByRole('spinbutton', {name: 'Minutes'}));
    await user.tab();

    expect(screen.getByText('A lag of zero may pull data before it is complete.')).toBeTruthy();
  });

  it('runs the connection test on the saved values, then goes on to Map Location Codes', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const {rowVersion} = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const {onSaved} = renderStep(READY, rowVersion, client);

    await user.click(screen.getByRole('button', {name: 'Test Connection'}));

    expect(await screen.findByText('Connection Successful')).toBeTruthy();
    expect(onSaved).toHaveBeenCalled();
    expect(screen.getByText('Connection test passed.')).toBeTruthy();
    expect(screen.queryByText(/required items? left/)).toBeNull();

    await user.click(screen.getByRole('button', {name: 'Next: Map Location Codes (HSLOC)'}));
    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.HSLOC}}));
  });

  it('asks for a re-check once the base URL of a passed test changes', async () => {
    const user = userEvent.setup();
    renderStep(READY, 'v1', new MockApiClient(), PASSED(true));
    expect(screen.getByText('Connection Successful')).toBeTruthy();
    expect(screen.getByText(/^Tested \d{1,2} Dec, \d{2}:\d{2}\.$/)).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Test Connection again'})).toBeTruthy();

    await user.type(screen.getByRole('textbox', {name: /FHIR Server Base URL/}), '/x');

    expect(screen.queryByText('Connection Successful')).toBeNull();
    expect(screen.getByText('Re-check: server URL changed since the last test')).toBeTruthy();
    expect(screen.getByText('Test the connection again. Until it passes, the Step 2 tasks stay locked.')).toBeTruthy();
  });

  it('asks for a re-check when the BFF reports the passed test as out of date', () => {
    renderStep(READY, 'v1', new MockApiClient(), PASSED(false));

    expect(screen.getByText('Re-check: connection settings changed since the last test')).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Test Connection again'})).toBeTruthy();
  });

  it('warns while a completed task is edited, lists what it locks, and undoes the changes', async () => {
    const user = userEvent.setup();
    renderStep(READY, 'v1', new MockApiClient(), PASSED(true), 'Complete');
    expect(screen.queryByText('You’re editing a completed task')).toBeNull();
    const url = screen.getByRole('textbox', {name: /FHIR Server Base URL/}) as HTMLInputElement;

    await user.clear(url);

    expect(screen.getByText('You’re editing a completed task')).toBeTruthy();
    expect(screen.getByText(/^With these changes this task isn’t complete \(1 required item left\)\. These tasks are locked until it is:$/)).toBeTruthy();
    expect(screen.getAllByText('Blocked')).toHaveLength(5);
    expect(screen.getByText('Map Encounter Codes')).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Undo my changes'}));

    expect(url.value).toBe(READY.fhirServerBaseUrl);
    expect(screen.getByText('Changes undone. Everything is as it was.')).toBeTruthy();
    expect(screen.queryByText('You’re editing a completed task')).toBeNull();
    expect(screen.getByText('Connection Successful')).toBeTruthy();
  });

  it('keeps the passed test and affects no other task when only an acquisition setting changes', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const draft = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const {rowVersion} = await client.testServerConnection(draft.rowVersion);
    const {onSaved} = renderStep(READY, rowVersion, client, PASSED(true), 'Complete');

    await user.type(screen.getByRole('spinbutton', {name: /retr/i}), '2');
    await user.tab();

    expect(screen.getByText('No other task is affected.')).toBeTruthy();
    expect(screen.queryByText('Blocked')).toBeNull();
    expect(screen.queryByText(/^Re-check:/)).toBeNull();
    expect(screen.getByText('Connection Successful')).toBeTruthy();

    await waitFor(() => expect(onSaved).toHaveBeenCalled(), {timeout: 4000});
    expect(screen.getByText('No other task is affected.')).toBeTruthy();
  });

  it('says Not started beside the title on a first visit, not Needs attention', () => {
    renderStep({}, null, new MockApiClient(), {}, 'Ready');

    expect(screen.getByText('Not started')).toBeTruthy();
    expect(screen.queryByText('Needs attention')).toBeNull();
  });

  it('shows the task status in the footer: what is left, complete, then edited', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const {rowVersion} = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    renderStep(READY, rowVersion, client);
    const footer = within(screen.getByRole('contentinfo'));
    expect(footer.getByText('Run the connection test')).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Test Connection'}));
    expect(await footer.findByText('Connection tested. Task complete')).toBeTruthy();

    await user.type(screen.getByRole('spinbutton', {name: /retr/i}), '2');
    expect(footer.getByText('Edited')).toBeTruthy();
    expect(footer.queryByText('Connection tested. Task complete')).toBeNull();
  });

  it('warns on an edit once the task is completed during the same visit', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const {rowVersion} = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    renderStep(READY, rowVersion, client);

    await user.click(screen.getByRole('button', {name: 'Test Connection'}));
    expect(await screen.findByText('Connection Successful')).toBeTruthy();
    expect(screen.queryByText('You’re editing a completed task')).toBeNull();

    await user.type(screen.getByRole('textbox', {name: /FHIR Server Base URL/}), '/x');

    expect(screen.getByText('You’re editing a completed task')).toBeTruthy();
  });

  it('offers Back to Home once a URL edit locks Step 2, and Next again after Undo', async () => {
    const user = userEvent.setup();
    renderStep(READY, 'v1', new MockApiClient(), PASSED(true), 'Complete');
    const footer = within(screen.getByRole('contentinfo'));
    expect(footer.getByRole('button', {name: 'Next: Map Location Codes (HSLOC)'})).toBeTruthy();

    await user.type(screen.getByRole('textbox', {name: /FHIR Server Base URL/}), '/x');

    const home = footer.getByRole('button', {name: 'Back to Home'});
    expect(footer.getByText('Run the connection test')).toBeTruthy();
    expect(footer.queryByRole('button', {name: /^Next/})).toBeNull();

    await user.click(home);
    expect(stub.navigate).not.toHaveBeenCalled();
    expect(document.activeElement).toBe(screen.getByRole('button', {name: 'Test Connection again'}));
    expect(await screen.findByText('Run the connection test to complete this task.')).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Undo my changes'}));
    expect(footer.getByRole('button', {name: 'Next: Map Location Codes (HSLOC)'})).toBeTruthy();
  });

  it('keeps Next when an edit leaves the task complete', async () => {
    const user = userEvent.setup();
    renderStep(READY, 'v1', new MockApiClient(), PASSED(true), 'Complete');

    await user.type(screen.getByRole('spinbutton', {name: /retr/i}), '2');

    expect(screen.getByRole('button', {name: 'Next: Map Location Codes (HSLOC)'})).toBeTruthy();
  });

  it('offers Back to Home on a later visit while the changed URL is untested', () => {
    renderStep(READY, 'v1', new MockApiClient(), PASSED(false), 'NeedsAttention');

    expect(screen.getByRole('button', {name: 'Back to Home'})).toBeTruthy();
  });

  it('previews Step 2 on a first visit, and shows what is missing instead of leaving', async () => {
    const user = userEvent.setup();
    renderStep({}, null, new MockApiClient(), {}, 'Ready');

    await user.click(screen.getByRole('button', {name: 'Next: Map Location Codes (HSLOC)'}));

    expect(stub.navigate).not.toHaveBeenCalled();
    expect(screen.queryByRole('button', {name: 'Back to Home'})).toBeNull();
  });

  it('shows the running test with Cancel test in place of the button, and cancels it', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const {rowVersion} = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    holdNextTest(client);
    renderStep(READY, rowVersion, client);

    await user.click(screen.getByRole('button', {name: 'Test Connection'}));
    expect(screen.getByText('Testing the connection…')).toBeTruthy();
    expect(screen.queryByRole('button', {name: 'Test Connection'})).toBeNull();
    const cancel = screen.getByRole('button', {name: 'Cancel test'});
    expect(document.activeElement).toBe(cancel);

    await user.click(cancel);

    expect(await screen.findByText('Test cancelled')).toBeTruthy();
    expect(await screen.findByText('Test cancelled. Nothing was changed.', undefined, {timeout: 3000})).toBeTruthy();
    expect(screen.queryByText('Testing the connection…')).toBeNull();
    expect(document.activeElement).toBe(screen.getByRole('button', {name: 'Test Connection again'}));
    expect((await client.getOnboardingTask(SERVER_TASK)).evidence.connectionTest).toBeFalsy();

    await user.click(screen.getByRole('button', {name: 'Test Connection again'}));
    expect(await screen.findByText('Connection Successful')).toBeTruthy();
    expect(screen.queryByText('Test cancelled')).toBeNull();
  });

  it('shows the recorded result when the test had finished before the cancel arrived', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const {rowVersion} = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const recordTest = client.testServerConnection.bind(client);
    holdNextTest(client);
    const {onSaved} = renderStep(READY, rowVersion, client);

    await user.click(screen.getByRole('button', {name: 'Test Connection'}));
    await recordTest(rowVersion);
    await user.click(screen.getByRole('button', {name: 'Cancel test'}));

    expect(await screen.findByText('Connection Successful')).toBeTruthy();
    expect(screen.getByText('Too late to cancel')).toBeTruthy();
    expect(screen.getByText('Too late to cancel. The test had already finished.')).toBeTruthy();
    await waitFor(() =>
      expect(onSaved).toHaveBeenLastCalledWith(expect.arrayContaining([expect.objectContaining({key: SERVER_TASK, status: 'Complete'})]))
    );
    expect((await client.getOnboardingTask(SERVER_TASK)).status).toBe('Complete');
    expect(screen.queryByText('Test cancelled')).toBeNull();
    expect(screen.queryByText('Test cancelled. Nothing was changed.')).toBeNull();
  });

  it('notices a test recorded just after the cancel, without waiting for an edit', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const {rowVersion} = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const recordTest = client.testServerConnection.bind(client);
    const readTask = client.getOnboardingTask.bind(client);
    holdNextTest(client);
    renderStep(READY, rowVersion, client);
    await user.click(screen.getByRole('button', {name: 'Test Connection'}));
    const read = vi.spyOn(client, 'getOnboardingTask').mockImplementationOnce(async key => {
      const before = await readTask(key);
      await recordTest(rowVersion);
      return before;
    });
    await user.click(screen.getByRole('button', {name: 'Cancel test'}));

    expect(await screen.findByText('Too late to cancel', undefined, {timeout: 3000})).toBeTruthy();
    expect(screen.queryByText('Test cancelled. Nothing was changed.')).toBeNull();
    read.mockRestore();
    await waitFor(async () => expect((await client.getOnboardingTask(SERVER_TASK)).status).toBe('Complete'));
  });

  it('does not take an earlier failed test for the cancelled one when the checks after the cancel fail', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const {rowVersion} = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const recordTest = client.testServerConnection.bind(client);
    const readTask = client.getOnboardingTask.bind(client);
    vi.spyOn(client, 'testServerConnection').mockImplementationOnce(async version => {
      const passed = await recordTest(version);
      return {...passed, result: {success: false, messageKey: 'fhirServerInfo.messages.testFailure'}};
    });
    renderStep(READY, rowVersion, client);
    await user.click(screen.getByRole('button', {name: 'Test Connection'}));
    expect(await screen.findByText('Connection Unsuccessful')).toBeTruthy();

    holdNextTest(client);
    const read = vi
      .spyOn(client, 'getOnboardingTask')
      .mockRejectedValueOnce(new TypeError('offline'))
      .mockRejectedValueOnce(new TypeError('offline'))
      .mockImplementation(async key => {
        const saved = await readTask(key);
        return {...saved, evidence: {connectionTest: {success: false, testedOn: '2026-12-18T09:00:00Z', isCurrent: true}}};
      });
    await user.click(await screen.findByRole('button', {name: 'Test Connection again'}));
    await user.click(screen.getByRole('button', {name: 'Cancel test'}));
    await screen.findByText('Test cancelled. Nothing was changed.', undefined, {timeout: 3000});
    expect(read).toHaveBeenCalledTimes(2);

    await user.click(screen.getByRole('button', {name: 'Increase Max Concurrent Requests'}));
    await waitFor(() => expect(read).toHaveBeenCalledTimes(3), {timeout: 4000});

    expect(screen.getByText('Test cancelled')).toBeTruthy();
    expect(screen.queryByText('Too late to cancel')).toBeNull();
  });

  it('completes a task whose passed test was recorded without the save that follows it, on Next', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const draft = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const {rowVersion} = await client.testServerConnection(draft.rowVersion);
    const save = vi.spyOn(client, 'saveOnboardingTask');
    renderStep(READY, rowVersion, client, PASSED(true), 'InProgress');

    await user.click(screen.getByRole('button', {name: /^Next/}));

    await waitFor(() => expect(stub.navigate).toHaveBeenCalled());
    expect(save).toHaveBeenCalledTimes(1);
  });

  it('saves the next edit after a cancel that came too late, and shows the test that completed the task', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const {rowVersion} = await client.saveOnboardingTask(SERVER_TASK, {...READY, maxRetries: 9}, null);
    const recordTest = client.testServerConnection.bind(client);
    holdNextTest(client);
    const {onSaved} = renderStep({...READY, maxRetries: 9}, rowVersion, client);

    await user.click(screen.getByRole('button', {name: 'Test Connection'}));
    await user.click(screen.getByRole('button', {name: 'Cancel test'}));
    await screen.findByText('Test cancelled. Nothing was changed.', undefined, {timeout: 3000});
    await recordTest(rowVersion);

    const retries = screen.getByRole('spinbutton', {name: /Max Retries/});
    await user.clear(retries);
    await user.type(retries, '8');
    await user.tab();

    expect(await screen.findByText('Connection Successful', undefined, {timeout: 4000})).toBeTruthy();
    expect(screen.getByText('Too late to cancel')).toBeTruthy();
    expect(screen.queryByText('Test cancelled')).toBeNull();
    expect(screen.queryByText('Run the connection test')).toBeNull();
    expect(screen.queryByText('This task was changed in another tab or by another person.')).toBeNull();
    expect(onSaved).toHaveBeenLastCalledWith(expect.arrayContaining([expect.objectContaining({key: SERVER_TASK, status: 'Complete'})]));
    expect((await client.getOnboardingTask(SERVER_TASK)).values?.maxRetries).toBe(8);
  });

  it('sends no test when a changed URL is cancelled at once, and asks for one again on return', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const draft = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const {rowVersion} = await client.testServerConnection(draft.rowVersion);
    const test = vi.spyOn(client, 'testServerConnection');
    const {unmount} = renderStep(READY, rowVersion, client, PASSED(true), 'Complete');

    const url = screen.getByRole('textbox', {name: /FHIR Server Base URL/});
    await user.clear(url);
    await user.paste('https://changed.example.org/R4');
    const save = client.saveOnboardingTask.bind(client);
    let release: () => void = () => undefined;
    const released = new Promise<void>(resolve => (release = resolve));
    vi.spyOn(client, 'saveOnboardingTask').mockImplementationOnce(async (...args) => {
      await released;
      return save(...args);
    });
    await user.click(screen.getByRole('button', {name: 'Test Connection again'}));
    await user.click(screen.getByRole('button', {name: 'Cancel test'}));
    release();

    expect(await screen.findByText('Test cancelled')).toBeTruthy();
    expect(screen.queryByText('Connection Successful')).toBeNull();
    expect(test).not.toHaveBeenCalled();
    unmount();

    const saved = await client.getOnboardingTask(SERVER_TASK);
    expect(saved.values?.fhirServerBaseUrl).toBe('https://changed.example.org/R4');
    expect(saved.status).not.toBe('Complete');
    renderStep(saved.values ?? undefined, saved.rowVersion, client, saved.evidence, saved.status);

    expect(screen.getByText(/^Re-check: /)).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Test Connection again'})).toBeTruthy();
    expect(screen.queryByText('Connection Successful')).toBeNull();
  });

  it('says it was too late when a re-test had already passed again, until the next test', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const draft = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const {rowVersion} = await client.testServerConnection(draft.rowVersion);
    const recordTest = client.testServerConnection.bind(client);
    holdNextTest(client);
    renderStep(READY, rowVersion, client, PASSED(true), 'Complete');

    await user.click(screen.getByRole('button', {name: 'Test Connection again'}));
    await recordTest(rowVersion);
    await user.click(screen.getByRole('button', {name: 'Cancel test'}));

    expect(await screen.findByText('Too late to cancel')).toBeTruthy();
    expect(screen.getByText('Connection Successful')).toBeTruthy();
    expect(screen.queryByText('Re-test cancelled. Your earlier passed test still stands.')).toBeNull();

    await user.click(screen.getByRole('button', {name: 'Test Connection again'}));
    expect(await screen.findByText('Connection test passed.')).toBeTruthy();
    expect(screen.queryByText('Too late to cancel')).toBeNull();
  });

  it('says it was too late when the result had arrived and was being saved', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const {rowVersion} = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const save = client.saveOnboardingTask.bind(client);
    let release: () => void = () => undefined;
    const released = new Promise<void>(resolve => (release = resolve));
    const saving = vi.spyOn(client, 'saveOnboardingTask').mockImplementationOnce(async (...args) => {
      await released;
      return save(...args);
    });
    renderStep(READY, rowVersion, client);

    await user.click(screen.getByRole('button', {name: 'Test Connection'}));
    await waitFor(() => expect(saving).toHaveBeenCalled());
    await user.click(screen.getByRole('button', {name: 'Cancel test'}));
    release();

    expect(await screen.findByText('Too late to cancel')).toBeTruthy();
    expect(screen.getByText('Connection Successful')).toBeTruthy();
  });

  it('keeps an earlier passed test when a re-test is cancelled', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const draft = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const {rowVersion} = await client.testServerConnection(draft.rowVersion);
    holdNextTest(client);
    renderStep(READY, rowVersion, client, PASSED(true), 'Complete');

    await user.click(screen.getByRole('button', {name: 'Test Connection again'}));
    expect(screen.queryByText('Connection Successful')).toBeNull();
    await user.click(screen.getByRole('button', {name: 'Cancel test'}));

    expect(await screen.findByText('Re-test cancelled. Your earlier passed test still stands.', undefined, {timeout: 3000})).toBeTruthy();
    expect(screen.getByText('Connection Successful')).toBeTruthy();
    expect(screen.queryByText('Test cancelled')).toBeNull();
  });

  it('opens the experts popup from the Learn more link and closes it with Got it', async () => {
    const user = userEvent.setup();
    renderStep();

    await user.click(screen.getByRole('button', {name: 'What finishes this task'}));
    await user.click(screen.getByRole('button', {name: 'Learn more: How to identify and work with your experts'}));

    expect(screen.getByRole('dialog', {name: 'How to identify and work with your experts'})).toBeTruthy();
    expect(screen.getByRole('button', {name: 'More in Help'})).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Got it'}));

    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('says the test failed when the server refuses the base URL', async () => {
    const user = userEvent.setup();
    renderStep(READY);
    const client = vi.spyOn(MockApiClient.prototype, 'testServerConnection').mockResolvedValue({
      rowVersion: 'v2',
      tasks: [],
      result: {success: false, messageKey: 'fhirServerInfo.messages.invalidBaseUrl'}
    });

    await user.click(screen.getByRole('button', {name: 'Test Connection'}));

    expect(await screen.findByText('Connection Unsuccessful')).toBeTruthy();
    expect(screen.getByText('Connection test failed.')).toBeTruthy();
    expect(screen.getByText('NHSNLink couldn’t use this base URL. Check it with IT and try again.')).toBeTruthy();
    expect(client).toHaveBeenCalled();
  });

  it('says the completed task was saved on leaving, and Undo puts its old values back', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const draft = await client.saveOnboardingTask(SERVER_TASK, READY, null);
    const {rowVersion} = await client.testServerConnection(draft.rowVersion);
    const save = vi.spyOn(client, 'saveOnboardingTask');
    const view = (open: boolean) => (
      <QueryClientProvider client={queryClient}>
        <ApiClientProvider client={client}>
          <NotificationProvider>
            <TaskFooterProvider>
              {open && <ServerStep facilityId="FAC-1" task={task(READY, rowVersion, PASSED(true), 'Complete')} onSaved={vi.fn()} onReload={vi.fn()} />}
            </TaskFooterProvider>
          </NotificationProvider>
        </ApiClientProvider>
      </QueryClientProvider>
    );
    const queryClient = queryClientWithTasks(['Facility']);
    const {rerender} = render(view(true));
    await user.type(screen.getByRole('textbox', {name: /FHIR Server Base URL/}), '/x');

    rerender(view(false));

    expect(screen.getByText(/^Set Up Server Connection saved, but it isn’t complete\. 5 tasks are locked until it is\.$/)).toBeTruthy();
    await user.click(screen.getByRole('button', {name: 'Undo'}));

    expect(await screen.findByText('Changes undone. Everything is as it was.')).toBeTruthy();
    expect(save).toHaveBeenLastCalledWith(SERVER_TASK, expect.objectContaining({fhirServerBaseUrl: READY.fhirServerBaseUrl}), expect.anything());
  });
});

describe('headerStatus', () => {
  it('tells an edit that keeps the task complete from one that breaks it', () => {
    const edit = {taskStatus: 'Complete', edited: true, errorCount: 0} as const;
    expect(headerStatus({...edit, ready: true}).labelKey).toBe('tasks.status.editing');
    expect(headerStatus({...edit, ready: false}).status).toBe(TASK_STATUS.ATTENTION);
  });

  it('counts the errors of a task that was never completed', () => {
    expect(headerStatus({taskStatus: 'InProgress', edited: false, ready: false, errorCount: 2})).toEqual({
      status: TASK_STATUS.PROGRESS,
      labelKey: 'tasks.status.errorsToFix',
      tone: CHIP_TONE.DANGER
    });
  });

  it('is the saved status otherwise', () => {
    expect(headerStatus({taskStatus: 'Ready', edited: false, ready: false, errorCount: 0})).toBe(TASK_STATUS_CHIP.Ready);
  });
});
