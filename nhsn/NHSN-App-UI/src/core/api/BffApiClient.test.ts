import {afterEach, beforeEach, describe, expect, it, vi} from 'vitest';
import {BffApiClient} from './BffApiClient';
import type {OnboardingTaskState, TaskSaved} from './contracts';
import {HTTP_STATUS, isPreconditionFailed} from './http';

const BASE = '/api/nhsn-app-bff';
const TASKS: OnboardingTaskState[] = [{key: 'Facility', status: 'Ready'}];
const SAVED: TaskSaved = {rowVersion: 'AAAB', tasks: TASKS};

const fetchMock = vi.fn<typeof fetch>();

function respond(body: unknown, status = 200) {
  fetchMock.mockResolvedValueOnce(new Response(body === undefined ? null : JSON.stringify(body), {status}));
}

function lastRequest() {
  const [url, init] = fetchMock.mock.lastCall!;
  return {url, method: init?.method, headers: init?.headers as Record<string, string>, body: init?.body};
}

describe('BffApiClient onboarding tasks', () => {
  beforeEach(() => vi.stubGlobal('fetch', fetchMock));
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it('reads the task list out of the BFF wrapper', async () => {
    respond({tasks: TASKS});

    await expect(new BffApiClient().getOnboardingTasks()).resolves.toEqual(TASKS);
    expect(lastRequest()).toMatchObject({url: `${BASE}/onboarding/tasks`, method: 'GET'});
  });

  it('reads one task by its key', async () => {
    respond({key: 'Server', status: 'InProgress', rowVersion: null, values: {}, evidence: {}});

    await new BffApiClient().getOnboardingTask('Server');
    expect(lastRequest().url).toBe(`${BASE}/onboarding/tasks/Server`);
  });

  it('reads every open task detail in one call, out of the BFF wrapper', async () => {
    const details = [{key: 'Facility', status: 'Complete', rowVersion: 'AAAA', values: {}, evidence: {}}];
    respond({tasks: details});

    await expect(new BffApiClient().getOnboardingTaskDetails()).resolves.toEqual(details);
    expect(lastRequest()).toMatchObject({url: `${BASE}/onboarding/tasks/details`, method: 'GET'});
  });

  it('saves with the RowVersion as If-Match, and keeps the request alive when asked', async () => {
    respond(SAVED, 202);

    await expect(
      new BffApiClient().saveOnboardingTask('Server', {fhirServerBaseUrl: 'https://fhir.example.org'}, 'AAAA', {keepalive: true})
    ).resolves.toEqual(SAVED);

    const request = lastRequest();
    expect(request).toMatchObject({url: `${BASE}/onboarding/tasks/Server`, method: 'PUT'});
    expect(request.headers['If-Match']).toBe('"AAAA"');
    expect(fetchMock.mock.lastCall![1]?.keepalive).toBe(true);
    expect(JSON.parse(request.body as string)).toEqual({fhirServerBaseUrl: 'https://fhir.example.org'});
  });

  it('leaves the code system ids out of an Encounter save', async () => {
    respond(SAVED, 202);

    await new BffApiClient().saveOnboardingTask(
      'Encounter',
      {codeSystems: ['https://a.org'], systemIds: ['system-0'], mappings: [{system: 'https://a.org', systemId: 'system-0', code: 'IP'}]},
      null
    );

    expect(JSON.parse(lastRequest().body as string)).toEqual({
      codeSystems: ['https://a.org'],
      mappings: [{system: 'https://a.org', code: 'IP'}]
    });
  });

  it('sends no If-Match before the task is first saved', async () => {
    respond(SAVED, 202);

    await new BffApiClient().saveOnboardingTask('Hsloc', {mappings: []}, null);
    expect(lastRequest().headers['If-Match']).toBeUndefined();
  });

  it('posts the evidence actions with If-Match', async () => {
    const client = new BffApiClient();

    respond({...SAVED, result: {success: true}});
    await client.testServerConnection('AAAA');
    expect(lastRequest()).toMatchObject({url: `${BASE}/onboarding/tasks/server/test-connection`, method: 'POST'});
    expect(lastRequest().headers['If-Match']).toBe('"AAAA"');

    respond({...SAVED, allListsFound: true, lists: []});
    await client.pullCensus('AAAB');
    expect(lastRequest()).toMatchObject({url: `${BASE}/onboarding/tasks/poi/census-pull`, method: 'POST'});
    expect(lastRequest().headers['If-Match']).toBe('"AAAB"');

    respond(SAVED);
    await client.reviewCensus('Valid', 'AAAC');
    expect(lastRequest()).toMatchObject({url: `${BASE}/onboarding/tasks/poi/census-review`, method: 'POST'});
    expect(JSON.parse(lastRequest().body as string)).toEqual({answer: 'Valid'});

    respond(SAVED);
    await client.reviewCensus('Valid', 'AAAC', 'ABC123');
    expect(JSON.parse(lastRequest().body as string)).toEqual({answer: 'Valid', usernameHash: 'ABC123'});

    respond({...SAVED, result: {success: true}, allFilesRead: true, files: []});
    await client.validateCernerCensus({username: 'svc', password: 'pw'}, 'AAAD');
    expect(lastRequest()).toMatchObject({url: `${BASE}/onboarding/tasks/poi/sftp-validation`, method: 'POST'});
    expect(lastRequest().headers['If-Match']).toBe('"AAAD"');
    expect(JSON.parse(lastRequest().body as string)).toEqual({username: 'svc', password: 'pw'});
  });

  it('waits for a census pull that takes longer than the default timeout', async () => {
    vi.useFakeTimers();
    try {
      fetchMock.mockImplementationOnce(
        (_url, init) =>
          new Promise((resolve, reject) => {
            init?.signal?.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError')));
            setTimeout(() => resolve(new Response(JSON.stringify({...SAVED, allListsFound: true, lists: []}))), 45_000);
          })
      );

      const pulled = new BffApiClient().pullCensus('AAAB');
      await vi.advanceTimersByTimeAsync(45_000);

      await expect(pulled).resolves.toMatchObject({allListsFound: true});
    } finally {
      vi.useRealTimers();
    }
  });

  it('tests the connection without If-Match before the first save', async () => {
    respond({...SAVED, result: {success: true}});

    await new BffApiClient().testServerConnection(null);
    expect(lastRequest().headers['If-Match']).toBeUndefined();
    expect(lastRequest().body).toBeUndefined();
  });

  it('aborts the connection test request with the caller', async () => {
    const run = new AbortController();
    fetchMock.mockImplementationOnce(
      (_url, init) =>
        new Promise((_resolve, reject) => {
          init?.signal?.addEventListener('abort', () => reject(new DOMException('cancelled', 'AbortError')));
        })
    );

    const outcome = new BffApiClient().testServerConnection('AAAA', run.signal).catch((caught: unknown) => caught);
    await vi.waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1));
    run.abort();
    expect(await outcome).toMatchObject({name: 'AbortError'});
  });

  it('rejects a connection test with a precondition failure when another save came first', async () => {
    respond({title: 'Precondition Failed'}, HTTP_STATUS.preconditionFailed);

    const error = await new BffApiClient().testServerConnection('AAAA').catch((caught: unknown) => caught);
    expect(isPreconditionFailed(error)).toBe(true);
  });

  it('completes an action-completed task', async () => {
    respond(SAVED);

    await new BffApiClient().completeOnboardingTask('Test');
    expect(lastRequest()).toMatchObject({url: `${BASE}/onboarding/tasks/Test/completion`, method: 'POST'});
  });

  it('selects the vendor and returns the task list out of the wrapper', async () => {
    respond({tasks: TASKS}, 202);

    await expect(new BffApiClient().selectVendor('Epic')).resolves.toEqual(TASKS);
    expect(lastRequest()).toMatchObject({url: `${BASE}/onboarding/vendor`, method: 'PUT'});
    expect(JSON.parse(lastRequest().body as string)).toEqual({vendor: 'Epic'});
  });

  it('renames the facility', async () => {
    respond(undefined, 204);

    await expect(new BffApiClient().renameFacility('St Mary North')).resolves.toBeUndefined();
    expect(lastRequest()).toMatchObject({url: `${BASE}/onboarding/facility-name`, method: 'PUT'});
    expect(JSON.parse(lastRequest().body as string)).toEqual({facilityName: 'St Mary North'});
  });
});

describe('BffApiClient downloads', () => {
  beforeEach(() => vi.stubGlobal('fetch', fetchMock));
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it('downloads the full worksheet', async () => {
    fetchMock.mockResolvedValueOnce(new Response('xlsx'));

    expect(await (await new BffApiClient().getWorksheet('full', 'en-US')).text()).toBe('xlsx');
    expect(lastRequest()).toMatchObject({url: `${BASE}/worksheets/full?locale=en-US`, method: 'GET'});
  });

  it('downloads a step worksheet by its id, in the requested locale', async () => {
    fetchMock.mockResolvedValueOnce(new Response('xlsx'));

    expect(await (await new BffApiClient().getWorksheet('server-connection', 'es')).text()).toBe('xlsx');
    expect(lastRequest()).toMatchObject({url: `${BASE}/worksheets/server-connection?locale=es`, method: 'GET'});
  });

  it('rejects a worksheet the BFF refuses before a vendor is chosen', async () => {
    fetchMock.mockResolvedValueOnce(new Response(JSON.stringify({title: 'Select an EHR vendor before downloading.'}), {status: 400}));

    await expect(new BffApiClient().getWorksheet('full', 'en-US')).rejects.toBeTruthy();
  });
});

describe('BffApiClient patients of interest', () => {
  beforeEach(() => vi.stubGlobal('fetch', fetchMock));
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it('reads one page of one list, with the split names', async () => {
    const page = {items: [{id: 'p1', name: 'Smith, Jane', lastName: 'Smith', firstName: 'Jane'}], page: 2, pageSize: 10, totalCount: 11};
    respond(page);

    await expect(new BffApiClient().getPatientListPage('admit-24-to-48', {page: 2, pageSize: 10})).resolves.toEqual(page);
    expect(lastRequest()).toMatchObject({url: `${BASE}/patients-of-interest/lists/admit-24-to-48/patients?page=2&pageSize=10`, method: 'GET'});
  });
});

describe('BffApiClient patient lists, filtered and exported', () => {
  beforeEach(() => vi.stubGlobal('fetch', fetchMock));
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it('sends the filter and the sort with the page', async () => {
    respond({items: [], page: 1, pageSize: 10, totalCount: 0});

    await new BffApiClient().getPatientListPage('admit-lt-24', {page: 1, pageSize: 10, search: 'Jane', sortBy: 'LastName', descending: true});

    expect(lastRequest().url).toBe(`${BASE}/patients-of-interest/lists/admit-lt-24/patients?page=1&pageSize=10&search=Jane&sortBy=LastName&descending=true`);
  });

  it('downloads one list as a file', async () => {
    fetchMock.mockResolvedValueOnce(new Response('id,last,first', {status: 200}));

    const blob = await new BffApiClient().exportPatientList('discharge-gt-48', 'es');

    expect(await blob.text()).toBe('id,last,first');
    expect(lastRequest()).toMatchObject({url: `${BASE}/patients-of-interest/lists/discharge-gt-48/export?locale=es`, method: 'GET'});
  });

  it('downloads all the lists as one file', async () => {
    fetchMock.mockResolvedValueOnce(new Response('zip', {status: 200}));

    await new BffApiClient().exportAllPatientLists('en-US');

    expect(lastRequest().url).toBe(`${BASE}/patients-of-interest/lists/export?locale=en-US`);
  });
});
