import type {ReactNode} from 'react';
import {act, renderHook} from '@testing-library/react';
import {afterEach, beforeEach, describe, expect, it, vi} from 'vitest';
import {ApiClientProvider} from '../../api/ApiClientContext';
import type {ConnectionTestResponse, ServerTaskValues, TaskSaved} from '../../api/contracts';
import {HttpError, HTTP_STATUS} from '../../api/http';
import {MockApiClient} from '../../../shell/mocks/MockApiClient';
import {
  AUTOSAVE_BACKUP_KEY_PREFIX,
  AUTOSAVE_DEBOUNCE_MS,
  AUTOSAVE_MAX_WAIT_MS,
  AUTOSAVE_RETRY_DELAYS_MS,
  AUTOSAVE_STATUS
} from './constants';
import {useTaskAutosave} from './useTaskAutosave';

const FACILITY_ID = 'FAC-1';
const BACKUP_KEY = `${AUTOSAVE_BACKUP_KEY_PREFIX}${FACILITY_ID}:Server`;
const URL_A: ServerTaskValues = {fhirServerBaseUrl: 'https://a.example.org'};
const URL_B: ServerTaskValues = {fhirServerBaseUrl: 'https://b.example.org'};
const URL_C: ServerTaskValues = {fhirServerBaseUrl: 'https://c.example.org'};
const HASH_A = 'hash-a';
const NO_KEEPALIVE = {keepalive: false};

function saved(rowVersion: string): TaskSaved {
  return {rowVersion, tasks: [{key: 'Server', status: 'InProgress'}]};
}

function problem(status: number, extensions?: Record<string, unknown>): HttpError {
  return new HttpError(status, 'https://bff/onboarding/tasks/server', {status, extensions});
}

function setup(initial: ServerTaskValues = {}, rowVersion: string | null = 'v1') {
  const client = new MockApiClient();
  const save = vi.spyOn(client, 'saveOnboardingTask');
  const onSaved = vi.fn();
  const wrapper = ({children}: {children: ReactNode}) => <ApiClientProvider client={client}>{children}</ApiClientProvider>;
  const hook = renderHook(
    ({values}: {values: ServerTaskValues}) =>
      useTaskAutosave({facilityId: FACILITY_ID, task: 'Server', values, rowVersion, dataHash: HASH_A, onSaved}),
    {wrapper, initialProps: {values: initial}}
  );
  return {client, save, onSaved, hook};
}

async function advance(ms: number) {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
}

describe('useTaskAutosave', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    window.sessionStorage.clear();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('saves once, 1.5 s after the last edit, with the RowVersion it was given', async () => {
    const {save, onSaved, hook} = setup();
    save.mockResolvedValue(saved('v2'));

    hook.rerender({values: URL_A});
    await advance(AUTOSAVE_DEBOUNCE_MS - 1);
    expect(save).not.toHaveBeenCalled();
    expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.pending);

    await advance(1);
    expect(save).toHaveBeenCalledTimes(1);
    expect(save).toHaveBeenCalledWith('Server', URL_A, 'v1', NO_KEEPALIVE);
    expect(onSaved).toHaveBeenCalledWith(saved('v2').tasks);
    expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.saved);
  });

  it('savedValues() reports what the BFF accepted, not edits made while the save was in flight', async () => {
    const {save, hook} = setup(URL_A);
    let resolve: (value: TaskSaved) => void = () => undefined;
    save.mockImplementation(() => new Promise(done => (resolve = done)));
    expect(hook.result.current.savedValues()).toEqual(URL_A);

    hook.rerender({values: URL_B});
    await advance(AUTOSAVE_DEBOUNCE_MS);
    hook.rerender({values: URL_C});
    await act(async () => resolve(saved('v2')));

    expect(hook.result.current.savedValues()).toEqual(URL_B);
  });

  it('sends nothing when the values match what the BFF holds', async () => {
    const {save, hook} = setup(URL_A);

    hook.rerender({values: {...URL_A}});
    await advance(AUTOSAVE_MAX_WAIT_MS);

    expect(save).not.toHaveBeenCalled();
  });

  it('saves at least every 10 s while the user keeps editing', async () => {
    const {save, hook} = setup();
    save.mockResolvedValue(saved('v2'));

    for (let second = 0; second < 10; second++) {
      hook.rerender({values: {fhirServerBaseUrl: `https://host-${second}.example.org`}});
      await advance(1000);
    }

    expect(save).toHaveBeenCalledTimes(1);
  });

  it('carries the RowVersion each save returned into the next', async () => {
    const {save, hook} = setup();
    save.mockResolvedValueOnce(saved('v2')).mockResolvedValueOnce(saved('v3'));

    hook.rerender({values: URL_A});
    await advance(AUTOSAVE_DEBOUNCE_MS);
    hook.rerender({values: URL_B});
    await advance(AUTOSAVE_DEBOUNCE_MS);

    expect(save).toHaveBeenNthCalledWith(2, 'Server', URL_B, 'v2', NO_KEEPALIVE);
  });

  it('sends one request at a time, with edits made meanwhile in one follow-up', async () => {
    const {save, hook} = setup();
    let finishFirst: (value: TaskSaved) => void = () => undefined;
    save
      .mockImplementationOnce(() => new Promise<TaskSaved>(resolve => {
        finishFirst = resolve;
      }))
      .mockResolvedValue(saved('v3'));

    hook.rerender({values: URL_A});
    await advance(AUTOSAVE_DEBOUNCE_MS);
    hook.rerender({values: URL_B});
    await advance(500);
    hook.rerender({values: URL_C});
    await advance(AUTOSAVE_DEBOUNCE_MS);
    expect(save).toHaveBeenCalledTimes(1);

    await act(async () => {
      finishFirst(saved('v2'));
      await vi.advanceTimersByTimeAsync(0);
    });

    expect(save).toHaveBeenCalledTimes(2);
    expect(save).toHaveBeenNthCalledWith(2, 'Server', URL_C, 'v2', NO_KEEPALIVE);
  });

  it('shows field errors on a 422 and does not retry', async () => {
    const {save, hook} = setup();
    save.mockRejectedValue(problem(HTTP_STATUS.unprocessableEntity, {errors: {fhirServerBaseUrl: ['invalidUrl']}}));

    hook.rerender({values: URL_A});
    await advance(AUTOSAVE_DEBOUNCE_MS);
    await advance(AUTOSAVE_RETRY_DELAYS_MS[AUTOSAVE_RETRY_DELAYS_MS.length - 1]);

    expect(save).toHaveBeenCalledTimes(1);
    expect(hook.result.current.status).toEqual({kind: AUTOSAVE_STATUS.invalid, errors: {fhirServerBaseUrl: ['invalidUrl']}});
  });

  it('keeps the field errors while the user corrects the value', async () => {
    const {save, hook} = setup();
    save.mockRejectedValueOnce(problem(HTTP_STATUS.unprocessableEntity, {errors: {fhirServerBaseUrl: ['invalidUrl']}}));

    hook.rerender({values: URL_A});
    await advance(AUTOSAVE_DEBOUNCE_MS);
    hook.rerender({values: URL_B});

    expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.invalid);
  });

  it('stops auto-saving after a 412', async () => {
    const {save, hook} = setup();
    save.mockRejectedValue(problem(HTTP_STATUS.preconditionFailed));

    hook.rerender({values: URL_A});
    await advance(AUTOSAVE_DEBOUNCE_MS);
    hook.rerender({values: URL_B});
    await advance(AUTOSAVE_MAX_WAIT_MS);

    expect(save).toHaveBeenCalledTimes(1);
    expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.conflict);
  });

  it('retries any other failure with back-off, sending the same values', async () => {
    const {save, hook} = setup();
    save.mockRejectedValueOnce(new TypeError('Failed to fetch')).mockResolvedValue(saved('v2'));

    hook.rerender({values: URL_A});
    await advance(AUTOSAVE_DEBOUNCE_MS);
    expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.retrying);

    await advance(AUTOSAVE_RETRY_DELAYS_MS[0]);

    expect(save).toHaveBeenCalledTimes(2);
    expect(save).toHaveBeenNthCalledWith(2, 'Server', URL_A, 'v1', NO_KEEPALIVE);
    expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.saved);
  });

  it('leave() sends what is pending and lets the user go', async () => {
    const {save, hook} = setup();
    save.mockResolvedValue(saved('v2'));

    hook.rerender({values: URL_A});
    let canLeave = false;
    await act(async () => {
      canLeave = await hook.result.current.leave();
    });

    expect(save).toHaveBeenCalledTimes(1);
    expect(canLeave).toBe(true);
  });

  it('leave() keeps the user on the page while a value is invalid', async () => {
    const {save, hook} = setup();
    save.mockRejectedValue(problem(HTTP_STATUS.unprocessableEntity, {errors: {}}));

    hook.rerender({values: URL_A});
    let canLeave = true;
    await act(async () => {
      canLeave = await hook.result.current.leave();
    });

    expect(canLeave).toBe(false);
  });

  it('runs an evidence action against saved values, adopts its RowVersion and forces a save', async () => {
    const {save, onSaved, hook} = setup();
    save.mockResolvedValueOnce(saved('v2')).mockResolvedValueOnce(saved('v4'));
    const response: ConnectionTestResponse = {...saved('v3'), result: {success: true, messageKey: 'ok'}};
    const action = vi.fn().mockResolvedValue(response);

    hook.rerender({values: URL_A});
    let result: ConnectionTestResponse | null = null;
    await act(async () => {
      result = await hook.result.current.runEvidenceAction(action);
    });

    expect(save).toHaveBeenNthCalledWith(1, 'Server', URL_A, 'v1', NO_KEEPALIVE);
    expect(action).toHaveBeenCalledWith('v2');
    expect(save).toHaveBeenNthCalledWith(2, 'Server', URL_A, 'v3', NO_KEEPALIVE);
    expect(onSaved).toHaveBeenCalledTimes(3);
    expect(result).toBe(response);
  });

  it('does not run an evidence action while edits cannot be saved', async () => {
    const {save, hook} = setup();
    save.mockRejectedValue(problem(HTTP_STATUS.unprocessableEntity, {errors: {}}));
    const action = vi.fn();

    hook.rerender({values: URL_A});
    let result: unknown = 'not run yet';
    await act(async () => {
      result = await hook.result.current.runEvidenceAction(action);
    });

    expect(action).not.toHaveBeenCalled();
    expect(result).toBeNull();
  });

  describe('after an evidence action whose outcome never arrived', () => {
    async function cancelledAction() {
      const context = setup(URL_A);
      const read = vi.spyOn(context.client, 'getOnboardingTask');
      await act(async () => {
        await expect(
          context.hook.result.current.runEvidenceAction(() => Promise.reject(new DOMException('cancelled', 'AbortError')))
        ).rejects.toThrow('cancelled');
      });
      return {...context, read};
    }

    const serverTask = (values: ServerTaskValues, dataHash: string | null) =>
      ({key: 'Server', status: 'InProgress', rowVersion: 'v2', dataHash, values, evidence: {}}) as const;

    it('adopts the RowVersion the action wrote and saves the next edit', async () => {
      const {save, hook, read} = await cancelledAction();
      read.mockResolvedValue(serverTask(URL_A, HASH_A));
      save.mockRejectedValueOnce(problem(HTTP_STATUS.preconditionFailed)).mockResolvedValueOnce(saved('v3'));

      hook.rerender({values: URL_B});
      await advance(AUTOSAVE_DEBOUNCE_MS);

      expect(save).toHaveBeenNthCalledWith(1, 'Server', URL_B, 'v1', NO_KEEPALIVE);
      expect(save).toHaveBeenNthCalledWith(2, 'Server', URL_B, 'v2', NO_KEEPALIVE);
      expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.saved);
    });

    it('adopts it for the next action too', async () => {
      const {save, hook, read} = await cancelledAction();
      read.mockResolvedValue(serverTask(URL_A, HASH_A));
      save.mockResolvedValue(saved('v4'));
      const action = vi.fn().mockRejectedValueOnce(problem(HTTP_STATUS.preconditionFailed)).mockResolvedValueOnce(saved('v3'));

      await act(async () => {
        await hook.result.current.runEvidenceAction(action);
      });

      expect(action.mock.calls).toEqual([['v1'], ['v2']]);
      expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.saved);
    });

    it('still reports a conflict when someone else changed the values', async () => {
      const {save, hook, read} = await cancelledAction();
      read.mockResolvedValue(serverTask(URL_C, 'hash-c'));
      save.mockRejectedValue(problem(HTTP_STATUS.preconditionFailed));

      hook.rerender({values: URL_B});
      await advance(AUTOSAVE_DEBOUNCE_MS);

      expect(save).toHaveBeenCalledTimes(1);
      expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.conflict);
    });

    it('is not misled by values Link returns spelled differently', async () => {
      const {save, hook, read} = await cancelledAction();
      read.mockResolvedValue(serverTask({...URL_A, maxRetries: 0, lagDuration: 'PT0S'}, HASH_A));
      save.mockRejectedValueOnce(problem(HTTP_STATUS.preconditionFailed)).mockResolvedValueOnce(saved('v3'));

      hook.rerender({values: URL_B});
      await advance(AUTOSAVE_DEBOUNCE_MS);

      expect(save).toHaveBeenNthCalledWith(2, 'Server', URL_B, 'v2', NO_KEEPALIVE);
      expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.saved);
    });

    it('compares with the hash of the last save, not the one the page opened with', async () => {
      const {save, hook, read} = await cancelledAction();
      save.mockResolvedValueOnce({...saved('v1b'), dataHash: 'hash-b'});
      hook.rerender({values: URL_B});
      await advance(AUTOSAVE_DEBOUNCE_MS);
      await act(async () => {
        await expect(hook.result.current.runEvidenceAction(() => Promise.reject(new TypeError('offline')))).rejects.toThrow();
      });
      read.mockResolvedValue(serverTask(URL_B, 'hash-b'));
      save.mockRejectedValueOnce(problem(HTTP_STATUS.preconditionFailed)).mockResolvedValueOnce(saved('v3'));

      hook.rerender({values: URL_C});
      await advance(AUTOSAVE_DEBOUNCE_MS);

      expect(save).toHaveBeenLastCalledWith('Server', URL_C, 'v2', NO_KEEPALIVE);
      expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.saved);
    });

    it('reports a conflict when the BFF has no hash to compare', async () => {
      const {save, hook, read} = await cancelledAction();
      read.mockResolvedValue(serverTask(URL_A, null));
      save.mockRejectedValue(problem(HTTP_STATUS.preconditionFailed));

      hook.rerender({values: URL_B});
      await advance(AUTOSAVE_DEBOUNCE_MS);

      expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.conflict);
    });

    it('treats a later 412 as a conflict once a save has gone through', async () => {
      const {save, hook, read} = await cancelledAction();
      save.mockResolvedValueOnce(saved('v2')).mockRejectedValueOnce(problem(HTTP_STATUS.preconditionFailed));

      hook.rerender({values: URL_B});
      await advance(AUTOSAVE_DEBOUNCE_MS);
      hook.rerender({values: URL_C});
      await advance(AUTOSAVE_DEBOUNCE_MS);

      expect(read).not.toHaveBeenCalled();
      expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.conflict);
    });

    it('retries while the action still holds the write lock', async () => {
      const {save, hook} = await cancelledAction();
      save.mockRejectedValueOnce(problem(HTTP_STATUS.conflict)).mockResolvedValueOnce(saved('v2'));

      hook.rerender({values: URL_B});
      await advance(AUTOSAVE_DEBOUNCE_MS);
      expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.retrying);
      await advance(AUTOSAVE_RETRY_DELAYS_MS[0]);

      expect(save).toHaveBeenCalledTimes(2);
      expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.saved);
    });
  });

  it('sends pending edits with keepalive when the page is hidden', async () => {
    const {save, hook} = setup();
    save.mockResolvedValue(saved('v2'));

    hook.rerender({values: URL_A});
    await act(async () => {
      window.dispatchEvent(new Event('pagehide'));
      await vi.advanceTimersByTimeAsync(0);
    });

    expect(save).toHaveBeenCalledWith('Server', URL_A, 'v1', {keepalive: true});
  });

  it('does not retry the closing save once the screen has unmounted', async () => {
    const {save, hook} = setup();
    save.mockRejectedValue(new Error('offline'));

    hook.rerender({values: URL_A});
    hook.unmount();
    await advance(AUTOSAVE_RETRY_DELAYS_MS[AUTOSAVE_RETRY_DELAYS_MS.length - 1] * 2);

    expect(save).toHaveBeenCalledTimes(1);
    expect(save).toHaveBeenCalledWith('Server', URL_A, 'v1', {keepalive: true});
    // The edits stay in the session backup for the next visit.
    expect(JSON.parse(window.sessionStorage.getItem(BACKUP_KEY) ?? 'null')).toEqual({values: URL_A, baseRowVersion: 'v1'});
  });

  it('backs up unsaved values and clears the backup once they are accepted', async () => {
    const {save, hook} = setup();
    save.mockResolvedValue(saved('v2'));

    hook.rerender({values: URL_A});
    expect(JSON.parse(window.sessionStorage.getItem(BACKUP_KEY) ?? 'null')).toEqual({values: URL_A, baseRowVersion: 'v1'});

    await advance(AUTOSAVE_DEBOUNCE_MS);
    expect(window.sessionStorage.getItem(BACKUP_KEY)).toBeNull();
  });

  it('offers a backup taken against the current RowVersion for restoring', () => {
    window.sessionStorage.setItem(BACKUP_KEY, JSON.stringify({values: URL_B, baseRowVersion: 'v1'}));

    const {hook} = setup(URL_A, 'v1');

    expect(hook.result.current.restored).toEqual(URL_B);
    expect(hook.result.current.backupDiscarded).toBe(false);
  });

  it('discards a backup taken against an older RowVersion, and says so', () => {
    window.sessionStorage.setItem(BACKUP_KEY, JSON.stringify({values: URL_B, baseRowVersion: 'v0'}));

    const {hook} = setup(URL_A, 'v1');

    expect(hook.result.current.restored).toBeNull();
    expect(hook.result.current.backupDiscarded).toBe(true);
    expect(window.sessionStorage.getItem(BACKUP_KEY)).toBeNull();
  });

  describe('gating on the client rules', () => {
    function setupGated(initial: ServerTaskValues = {}) {
      const client = new MockApiClient();
      const save = vi.spyOn(client, 'saveOnboardingTask');
      const wrapper = ({children}: {children: ReactNode}) => <ApiClientProvider client={client}>{children}</ApiClientProvider>;
      const hook = renderHook(
        ({values, canSave}: {values: ServerTaskValues; canSave: boolean}) =>
          useTaskAutosave({facilityId: FACILITY_ID, task: 'Server', values, rowVersion: 'v1', onSaved: vi.fn(), canSave}),
        {wrapper, initialProps: {values: initial, canSave: true}}
      );
      return {save, hook};
    }

    it('sends nothing while canSave is false, including on leave and when hidden', async () => {
      const {save, hook} = setupGated();

      hook.rerender({values: URL_A, canSave: false});
      await advance(AUTOSAVE_MAX_WAIT_MS);
      window.dispatchEvent(new Event('visibilitychange'));
      let left = true;
      await act(async () => {
        left = await hook.result.current.leave();
      });

      expect(save).not.toHaveBeenCalled();
      expect(left).toBe(false);
      expect(hook.result.current.status.kind).toBe(AUTOSAVE_STATUS.invalid);
    });

    it('saves as soon as the values become valid again', async () => {
      const {save, hook} = setupGated();
      save.mockResolvedValue(saved('v2'));

      hook.rerender({values: URL_A, canSave: false});
      hook.rerender({values: URL_B, canSave: true});
      await advance(AUTOSAVE_DEBOUNCE_MS);

      expect(save).toHaveBeenCalledTimes(1);
      expect(save).toHaveBeenCalledWith('Server', URL_B, 'v1', NO_KEEPALIVE);
    });

    it('does not resend values the BFF already refused', async () => {
      const {save, hook} = setupGated();
      save.mockRejectedValueOnce(problem(HTTP_STATUS.unprocessableEntity, {errors: {fhirServerBaseUrl: ['invalidUrl']}}));
      save.mockResolvedValue(saved('v2'));

      hook.rerender({values: URL_A, canSave: true});
      await advance(AUTOSAVE_DEBOUNCE_MS);
      hook.rerender({values: URL_B, canSave: true});
      hook.rerender({values: URL_A, canSave: true});
      await advance(AUTOSAVE_DEBOUNCE_MS);

      expect(save).toHaveBeenCalledTimes(1);
      expect(hook.result.current.status).toEqual({kind: AUTOSAVE_STATUS.invalid, errors: {fhirServerBaseUrl: ['invalidUrl']}});
    });

    it('stops on a 409 and reports its error code without retrying', async () => {
      const {save, hook} = setupGated();
      save.mockRejectedValue(problem(HTTP_STATUS.conflict, {errorCode: 'taskNotAvailable'}));

      hook.rerender({values: URL_A, canSave: true});
      await advance(AUTOSAVE_DEBOUNCE_MS);
      hook.rerender({values: URL_C, canSave: true});
      await advance(AUTOSAVE_RETRY_DELAYS_MS[0] + AUTOSAVE_DEBOUNCE_MS);

      expect(save).toHaveBeenCalledTimes(1);
      expect(hook.result.current.status).toEqual({kind: AUTOSAVE_STATUS.blocked, errorCode: 'taskNotAvailable'});
    });

    it('discard() drops pending edits so nothing sends them', async () => {
      const {save, hook} = setupGated(URL_A);

      hook.rerender({values: URL_B, canSave: true});
      let restoredValues: ServerTaskValues | undefined;
      act(() => {
        restoredValues = hook.result.current.discard();
      });
      await advance(AUTOSAVE_MAX_WAIT_MS);

      expect(restoredValues).toEqual(URL_A);
      expect(save).not.toHaveBeenCalled();
    });
  });
});
