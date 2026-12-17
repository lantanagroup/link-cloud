import type {ReactNode} from 'react';
import i18n from 'i18next';
import {act, renderHook} from '@testing-library/react';
import {afterEach, beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {ApiClientProvider} from '../../api/ApiClientContext';
import type {ServerTaskValues, TaskSaved} from '../../api/contracts';
import {HttpError, HTTP_STATUS} from '../../api/http';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {MockApiClient} from '../../../shell/mocks/MockApiClient';
import {AUTOSAVE_DEBOUNCE_MS, AUTOSAVE_STATUS} from './constants';
import {useTaskForm} from './useTaskForm';

const SAVED: TaskSaved = {rowVersion: 'v2', tasks: [{key: 'Server', status: 'InProgress'}]};

function setup(initialValues: ServerTaskValues = {}) {
  const client = new MockApiClient();
  const save = vi.spyOn(client, 'saveOnboardingTask').mockResolvedValue(SAVED);
  const wrapper = ({children}: {children: ReactNode}) => <ApiClientProvider client={client}>{children}</ApiClientProvider>;
  const hook = renderHook(
    () => useTaskForm({facilityId: 'FAC-1', task: 'Server', initialValues, rowVersion: 'v1', onSaved: vi.fn()}),
    {wrapper}
  );
  return {save, hook};
}

async function advance(ms: number) {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
}

describe('useTaskForm', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  beforeEach(() => {
    vi.useFakeTimers();
    window.sessionStorage.clear();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('never sends a value with a format error, and shows the error once the field is left', async () => {
    const {save, hook} = setup();

    act(() => hook.result.current.field('fhirServerBaseUrl').onChange('not a url'));
    expect(hook.result.current.field('fhirServerBaseUrl').error).toBeUndefined();

    act(() => hook.result.current.field('fhirServerBaseUrl').onBlur());
    expect(hook.result.current.field('fhirServerBaseUrl').error).toBe('Enter a full http:// or https:// address with a real host name.');

    await advance(AUTOSAVE_DEBOUNCE_MS * 2);
    expect(save).not.toHaveBeenCalled();
    expect(hook.result.current.autosave.status.kind).toBe(AUTOSAVE_STATUS.invalid);
  });

  it('refuses to leave while a value is bad, and shows the summary', async () => {
    const {save, hook} = setup();
    act(() => hook.result.current.field('fhirServerBaseUrl').onChange('https://fhir'));

    let left = true;
    await act(async () => {
      left = await hook.result.current.leave();
    });

    expect(left).toBe(false);
    expect(hook.result.current.showSummary).toBe(true);
    expect(save).not.toHaveBeenCalled();
  });

  it('saves an incomplete task as a draft and lets the user leave', async () => {
    const {save, hook} = setup();
    act(() => hook.result.current.field('fhirServerBaseUrl').onChange('https://fhir.example.org'));

    await advance(AUTOSAVE_DEBOUNCE_MS);
    expect(save).toHaveBeenCalledWith('Server', {fhirServerBaseUrl: 'https://fhir.example.org'}, 'v1', {keepalive: false});
    expect(hook.result.current.check.missing).toContain('maxConcurrentRequests');

    let left = false;
    await act(async () => {
      left = await hook.result.current.leave();
    });
    expect(left).toBe(true);
  });

  it('shows required only after a leave attempt', async () => {
    const {hook} = setup();
    expect(hook.result.current.error('maxConcurrentRequests')).toBeUndefined();

    await act(async () => {
      await hook.result.current.leave();
    });
    expect(hook.result.current.error('maxConcurrentRequests')).toBe('This field is required.');
  });

  it("shows the BFF's refusal on the field until that field is edited", async () => {
    const {save, hook} = setup();
    save.mockRejectedValueOnce(
      new HttpError(HTTP_STATUS.unprocessableEntity, 'https://bff/onboarding/tasks/server', {
        status: HTTP_STATUS.unprocessableEntity,
        extensions: {errors: {fhirServerBaseUrl: ['invalidUrl']}}
      })
    );

    act(() => hook.result.current.field('fhirServerBaseUrl').onChange('https://fhir.example.org'));
    await advance(AUTOSAVE_DEBOUNCE_MS);
    expect(hook.result.current.field('fhirServerBaseUrl').error).toBeDefined();
    expect(hook.result.current.hasBlockingErrors).toBe(true);

    act(() => hook.result.current.field('fhirServerBaseUrl').onChange('https://fhir2.example.org'));
    expect(hook.result.current.field('fhirServerBaseUrl').error).toBeUndefined();
    expect(hook.result.current.hasBlockingErrors).toBe(false);
  });

  it('discards back to the last saved values', () => {
    const {hook} = setup({fhirServerBaseUrl: 'https://fhir.example.org'});
    act(() => hook.result.current.field('fhirServerBaseUrl').onChange('bad'));
    expect(hook.result.current.hasBlockingErrors).toBe(true);

    act(() => hook.result.current.discard());
    expect(hook.result.current.values).toEqual({fhirServerBaseUrl: 'https://fhir.example.org'});
    expect(hook.result.current.hasBlockingErrors).toBe(false);
  });

  it('keeps the user here with the summary when a save fails, and lets them leave after discarding', async () => {
    const {save, hook} = setup();
    save.mockRejectedValue(new Error('offline'));
    act(() => hook.result.current.field('fhirServerBaseUrl').onChange('https://fhir.example.org'));

    let left = true;
    await act(async () => {
      left = await hook.result.current.leave();
    });
    expect(left).toBe(false);
    expect(hook.result.current.showSummary).toBe(true);

    act(() => hook.result.current.discard());
    expect(hook.result.current.showSummary).toBe(false);
    await act(async () => {
      left = await hook.result.current.leave();
    });
    expect(left).toBe(true);
  });

  it('lets the user leave after a conflict, since nothing here can be saved', async () => {
    const {save, hook} = setup();
    save.mockRejectedValueOnce(new HttpError(HTTP_STATUS.preconditionFailed, 'https://bff/onboarding/tasks/server', undefined));
    act(() => hook.result.current.field('fhirServerBaseUrl').onChange('https://fhir.example.org'));
    await advance(AUTOSAVE_DEBOUNCE_MS);
    expect(hook.result.current.autosave.status.kind).toBe(AUTOSAVE_STATUS.conflict);

    let left = false;
    await act(async () => {
      left = await hook.result.current.leave();
    });
    expect(left).toBe(true);
  });
});
