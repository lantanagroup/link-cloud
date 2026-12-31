import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { IRubricCheck, IRubricRunResult } from '../../../interfaces/validation/rubric.interface';
import { AppConfigService } from '../../app-config.service';
import { RubricApiError, RubricService } from './rubric.service';

const BASE = '/api/validation/rubrics';

function envelope<T>(data: T) {
  return { status: 200, message: 'OK', timestamp: '2026-09-08T10:15:30.184Z', data };
}

describe('RubricService', () => {
  let service: RubricService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AppConfigService, useValue: { config: { baseApiUrl: '/api' } } }
      ]
    });
    service = TestBed.inject(RubricService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  describe('listRubrics', () => {
    it('asks for the first page of 20 when given nothing, with no status and no sort', () => {
      service.listRubrics().subscribe();

      const request = http.expectOne(r => r.url === BASE);
      expect(request.request.params.get('page')).toBe('0');
      expect(request.request.params.get('size')).toBe('20');
      expect(request.request.params.has('status')).toBeFalse();
      expect(request.request.params.has('sort')).toBeFalse();
      request.flush(envelope({ content: [], page: 0, size: 20, totalElements: 0, totalPages: 0 }));
    });

    it('passes the status, page, size and sort it is given', () => {
      service.listRubrics({ status: 'DRAFT', page: 2, size: 50, sortBy: 'updatedAt', sortDirection: 'desc' }).subscribe();

      const request = http.expectOne(r => r.url === BASE);
      expect(request.request.params.get('status')).toBe('DRAFT');
      expect(request.request.params.get('page')).toBe('2');
      expect(request.request.params.get('size')).toBe('50');
      expect(request.request.params.get('sort')).toBe('updatedAt,desc');
      request.flush(envelope({ content: [], page: 2, size: 50, totalElements: 0, totalPages: 0 }));
    });

    it('passes a search (trimmed), an owner and allVersions, and leaves each out when it is not asked for', () => {
      service.listRubrics({ search: '  core ', owner: 'lcg', allVersions: true }).subscribe();

      const request = http.expectOne(r => r.url === BASE);
      expect(request.request.params.get('search')).toBe('core');
      expect(request.request.params.get('owner')).toBe('lcg');
      expect(request.request.params.get('allVersions')).toBe('true');
      request.flush(envelope({ content: [], page: 0, size: 20, totalElements: 0, totalPages: 0 }));

      service.listRubrics({ search: '   ', owner: '', allVersions: false }).subscribe();

      const plain = http.expectOne(r => r.url === BASE);
      expect(plain.request.params.has('search')).toBeFalse();
      expect(plain.request.params.has('owner')).toBeFalse();
      expect(plain.request.params.has('allVersions')).toBeFalse();
      plain.flush(envelope({ content: [], page: 0, size: 20, totalElements: 0, totalPages: 0 }));
    });

    it('returns the page inside the envelope', () => {
      const page = { content: [{ rubricId: 'a' }], page: 0, size: 20, totalElements: 1, totalPages: 1 };
      let received: unknown;

      service.listRubrics().subscribe(result => received = result);
      http.expectOne(r => r.url === BASE).flush(envelope(page));

      expect(received).toEqual(page);
    });

    it('returns an empty page when the service answers with no body', () => {
      let received: { content: unknown[]; totalElements: number } | undefined;

      service.listRubrics({ size: 10 }).subscribe(result => received = result);
      http.expectOne(r => r.url === BASE).flush(null);

      expect(received?.content).toEqual([]);
      expect(received?.totalElements).toBe(0);
    });
  });

  it('getRubric encodes the id and returns the rubric inside the envelope', () => {
    let received: unknown;

    service.getRubric('a b/c').subscribe(result => received = result);
    http.expectOne(`${BASE}/a%20b%2Fc`).flush(envelope({ rubricId: 'a b/c' }));

    expect(received).toEqual({ rubricId: 'a b/c' });
  });

  it('getVersion asks for the version under its rubric', () => {
    let received: unknown;

    service.getVersion('piqi.core', '1.2.0').subscribe(result => received = result);
    http.expectOne(`${BASE}/piqi.core/versions/1.2.0`).flush(envelope({ semver: '1.2.0' }));

    expect(received).toEqual({ semver: '1.2.0' });
  });

  it('getEvents returns the events, or none when the envelope has no data', () => {
    let first: unknown;
    let second: unknown;

    service.getEvents('r').subscribe(result => first = result);
    http.expectOne(`${BASE}/r/events`).flush(envelope([{ eventId: 'e' }]));
    service.getEvents('r').subscribe(result => second = result);
    http.expectOne(`${BASE}/r/events`).flush({ status: 200, message: 'OK', timestamp: 't' });

    expect(first).toEqual([{ eventId: 'e' }]);
    expect(second).toEqual([]);
  });

  it('getVersionOwners returns the owners the versions have', () => {
    let received: unknown;

    service.getVersionOwners().subscribe(result => received = result);
    http.expectOne(`${BASE}/$rubric-owners`).flush(envelope(['QA team', 'Radiology']));

    expect(received).toEqual(['QA team', 'Radiology']);
  });

  it('getOwners returns the owners', () => {
    let received: unknown;

    service.getOwners().subscribe(result => received = result);
    http.expectOne(`${BASE}/$owners`).flush(envelope(['lantana', 'lcg']));

    expect(received).toEqual(['lantana', 'lcg']);
  });

  it('searchCopySources asks the service for the rubric ids matching the search', () => {
    let received: unknown;

    service.searchCopySources(' test ').subscribe(result => received = result);
    http.expectOne(`${BASE}/$search-rubric-ids?search=test&page=0&size=20`).flush(envelope({
      content: [{ rubricId: 'test-test', versions: [{ semver: '1.0.0', description: 'Test' }] }], page: 0, size: 20, totalElements: 1, totalPages: 1
    }));

    expect(received).toEqual([{ rubricId: 'test-test', versions: [{ semver: '1.0.0', description: 'Test' }] }]);
  });

  describe('getSettings', () => {
    it('asks once, however many ask', () => {
      const received: unknown[] = [];

      service.getSettings().subscribe(result => received.push(result));
      service.getSettings().subscribe(result => received.push(result));
      http.expectOne(`${BASE}/$settings`).flush(envelope({ pipelineRubricId: 'piqi.core' }));
      service.getSettings().subscribe(result => received.push(result));

      expect(received).toEqual([
        { pipelineRubricId: 'piqi.core' }, { pipelineRubricId: 'piqi.core' }, { pipelineRubricId: 'piqi.core' }]);
    });

    it('gives null instead of failing when the settings cannot be read, and asks again next time', () => {
      let first: unknown = 'unset';
      let second: unknown = 'unset';

      service.getSettings().subscribe(result => first = result);
      http.expectOne(`${BASE}/$settings`).flush('nope', { status: 500, statusText: 'Server Error' });
      service.getSettings().subscribe(result => second = result);
      http.expectOne(`${BASE}/$settings`).flush(envelope({ pipelineRubricId: 'piqi.core' }));

      expect(first).toBeNull();
      expect(second).toEqual({ pipelineRubricId: 'piqi.core' });
    });

    it('remembers why the settings could not be read, and forgets it once they are', () => {
      service.getSettings().subscribe();
      http.expectOne(`${BASE}/$settings`).flush('nope', { status: 503, statusText: 'Unavailable' });
      expect(service.settingsError).toBe('The Validation service returned an error (503).');
      service.getSettings().subscribe();
      http.expectOne(`${BASE}/$settings`).flush(envelope({ pipelineRubricId: 'piqi.core' }));
      expect(service.settingsError).toBeNull();
    });
  });

  describe('exportDefinition', () => {
    const URL = `${BASE}/piqi.core/versions/1.2.0/definition`;

    it('asks for YAML with the Accept header and returns the text as it came', () => {
      let received: unknown;

      service.exportDefinition('piqi.core', '1.2.0', 'yaml').subscribe(result => received = result);
      const request = http.expectOne(URL);
      expect(request.request.headers.get('Accept')).toBe('application/yaml');
      expect(request.request.responseType).toBe('text');
      request.flush('id: piqi.core\nsemver: 1.2.0\n');

      expect(received).toBe('id: piqi.core\nsemver: 1.2.0\n');
    });

    it('asks for JSON otherwise, and does not parse it', () => {
      let received: unknown;

      service.exportDefinition('piqi.core', '1.2.0', 'json').subscribe(result => received = result);
      const request = http.expectOne(URL);
      expect(request.request.headers.get('Accept')).toBe('application/json');
      request.flush('{\n  "id" : "piqi.core"\n}');

      expect(received).toBe('{\n  "id" : "piqi.core"\n}');
    });

    it('reads the service\'s message out of an error that arrives as text', () => {
      let caught: RubricApiError | undefined;

      service.exportDefinition('piqi.core', '1.2.0', 'yaml').subscribe({ error: error => caught = error });
      http.expectOne(URL).flush(
        JSON.stringify({ status: 404, message: 'Rubric version not found', timestamp: 't' }),
        { status: 404, statusText: 'Not Found' });

      expect(caught?.message).toBe('Rubric version not found');
      expect(caught?.notFound).toBeTrue();
    });
  });

  describe('validateText and validate', () => {
    it('sends YAML as YAML and JSON as JSON, as the text it was given', () => {
      service.validateText('id: piqi.core\n', 'yaml').subscribe();
      const yaml = http.expectOne(`${BASE}/$validate`);
      expect(yaml.request.method).toBe('POST');
      expect(yaml.request.headers.get('Content-Type')).toBe('application/yaml');
      expect(yaml.request.body).toBe('id: piqi.core\n');
      yaml.flush(envelope({ valid: true, errors: [] }));

      service.validate({ id: 'piqi.core' } as never).subscribe();
      const json = http.expectOne(`${BASE}/$validate`);
      expect(json.request.headers.get('Content-Type')).toBe('application/json');
      expect(json.request.body).toBe('{"id":"piqi.core"}');
      json.flush(envelope({ valid: true, errors: [] }));
    });

    it('returns a result for a definition that is not valid, rather than failing', () => {
      let received: { valid: boolean; errors: string[] } | undefined;

      service.validateText('id: x', 'yaml').subscribe(result => received = result);
      http.expectOne(`${BASE}/$validate`).flush(envelope({ valid: false, errors: ['id: too short'] }));

      expect(received).toEqual({ valid: false, errors: ['id: too short'] });
    });

    it('gives a result an empty list of errors when the service left it out', () => {
      let received: { valid: boolean; errors: string[] } | undefined;

      service.validateText('id: x', 'yaml').subscribe(result => received = result);
      http.expectOne(`${BASE}/$validate`).flush(envelope({ valid: true }));

      expect(received?.errors).toEqual([]);
    });
  });

  describe('saveDraft', () => {
    const definition = { id: 'piqi.core', semver: '1.1.0' } as never;

    it('posts the definition to its rubric, with no precondition unless one is given', () => {
      let received: unknown;

      service.saveDraft(definition).subscribe(result => received = result);
      const request = http.expectOne(`${BASE}/piqi.core/versions`);
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toBe('{"id":"piqi.core","semver":"1.1.0"}');
      expect(request.request.headers.has('If-Match')).toBeFalse();
      expect(request.request.headers.has('If-None-Match')).toBeFalse();
      request.flush(envelope({ semver: '1.1.0', checksum: 'abc' }));

      expect(received).toEqual({ semver: '1.1.0', checksum: 'abc' });
    });

    it('sends the checksum it expects as an entity tag', () => {
      service.saveDraft(definition, { expectedChecksum: 'abc123' }).subscribe();

      const request = http.expectOne(`${BASE}/piqi.core/versions`);
      expect(request.request.headers.get('If-Match')).toBe('"abc123"');
      request.flush(envelope({}));
    });

    it('says the version must not exist yet', () => {
      service.saveDraft(definition, { mustNotExist: true }).subscribe();

      const request = http.expectOne(`${BASE}/piqi.core/versions`);
      expect(request.request.headers.get('If-None-Match')).toBe('*');
      request.flush(envelope({}));
    });

    it('fails with the kind of refusal: a precondition, a conflict, or problems with the definition', () => {
      const failures: RubricApiError[] = [];
      const refuse = (status: number, body: object) => {
        service.saveDraft(definition).subscribe({ error: error => failures.push(error) });
        http.expectOne(`${BASE}/piqi.core/versions`).flush(body, { status, statusText: 'Refused' });
      };

      refuse(412, { status: 412, message: 'changed' });
      refuse(409, { status: 409, message: 'immutable' });
      refuse(400, { status: 400, message: 'Invalid rubric definition', errors: ['owner: too long'] });

      expect(failures.map(f => [f.preconditionFailed, f.conflict, f.errors])).toEqual([
        [true, false, []], [false, true, []], [false, false, ['owner: too long']]]);
    });
  });

  it('deleteDraft deletes the version and completes with nothing', () => {
    let completed = false;

    service.deleteDraft('piqi.core', '1.1.0').subscribe({ complete: () => completed = true });
    const request = http.expectOne(`${BASE}/piqi.core/versions/1.1.0`);
    expect(request.request.method).toBe('DELETE');
    expect(request.request.headers.has('If-Match')).toBeFalse();
    request.flush(null, { status: 204, statusText: 'No Content' });

    expect(completed).toBeTrue();
  });

  it('deleteDraft sends the checksum it was given as If-Match, and a draft saved since fails as preconditionFailed', () => {
    let failure: RubricApiError | undefined;

    service.deleteDraft('piqi.core', '1.1.0', 'sum-1').subscribe({ error: error => failure = error });
    const request = http.expectOne(`${BASE}/piqi.core/versions/1.1.0`);
    expect(request.request.headers.get('If-Match')).toBe('"sum-1"');
    request.flush({ message: 'changed' }, { status: 412, statusText: 'Precondition Failed' });

    expect(failure?.preconditionFailed).toBeTrue();
  });

  describe('publish and retire', () => {
    const summary = { rubricVersionId: 2, rubricId: 'piqi.core', semver: '1.1.0', status: 'PUBLISHED', checksum: 'abc' };

    it('posts to the version\'s publish action with no body', () => {
      let published: unknown;
      service.publish('piqi.core', '1.1.0').subscribe(result => published = result);

      const request = http.expectOne(`${BASE}/piqi.core/versions/1.1.0/$publish`);
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toBeNull();
      request.flush(envelope(summary));
      expect(published).toEqual(summary);
    });

    it('posts to the version\'s retire action', () => {
      service.retire('piqi.core', '1.1.0').subscribe();

      const request = http.expectOne(`${BASE}/piqi.core/versions/1.1.0/$retire`);
      expect(request.request.method).toBe('POST');
      request.flush(envelope({ ...summary, status: 'RETIRED' }));
    });

    it('fails with a conflict when the service refuses, with its reason', () => {
      let failure: RubricApiError | undefined;
      service.publish('piqi.core', '1.1.0').subscribe({ error: error => failure = error });

      http.expectOne(`${BASE}/piqi.core/versions/1.1.0/$publish`).flush(
        { status: 409, message: 'no dry run has been completed for this version' }, { status: 409, statusText: 'Conflict' });

      expect(failure?.conflict).toBeTrue();
      expect(failure?.message).toBe('no dry run has been completed for this version');
    });
  });

  describe('dryRun', () => {
    const URL = '/api/validation/v2/rubrics/piqi.core/versions/1.1.0/$dry-run';

    it('posts the sample as the payload to the version\'s dry run, and returns what it found', () => {
      const found = { rubricId: 'piqi.core', rubricVersion: '1.1.0', status: 'ACCEPTABLE', findings: [] };
      let result: unknown;
      service.dryRun('piqi.core', '1.1.0', { resourceType: 'Patient' }).subscribe(value => result = value);

      const request = http.expectOne(URL);
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toEqual({ payload: { resourceType: 'Patient' } });
      request.flush(envelope(found));
      expect(result).toEqual(found);
    });

    it('fails with the service\'s reason when the sample is not FHIR', () => {
      let failure: RubricApiError | undefined;
      service.dryRun('piqi.core', '1.1.0', { resourceType: 'Nope' }).subscribe({ error: error => failure = error });

      http.expectOne(URL).flush(
        { status: 400, message: 'Failed to parse FHIR payload: Unknown resource name' }, { status: 400, statusText: 'Bad Request' });

      expect(failure?.status).toBe(400);
      expect(failure?.message).toContain('Unknown resource name');
    });
  });

  describe('a failed call', () => {
    function failure(run: () => void): RubricApiError {
      let caught: RubricApiError | undefined;
      service.getRubric('nope').subscribe({ error: error => caught = error });
      run();
      expect(caught).toBeInstanceOf(RubricApiError);
      return caught as RubricApiError;
    }

    it('carries the message and status the service gave', () => {
      const error = failure(() => http.expectOne(`${BASE}/nope`).flush(
        { status: 404, message: 'Rubric not found: nope', timestamp: 't' }, { status: 404, statusText: 'Not Found' }));

      expect(error.message).toBe('Rubric not found: nope');
      expect(error.status).toBe(404);
      expect(error.notFound).toBeTrue();
      expect(error.errors).toEqual([]);
    });

    it('carries the list of errors when the service gave one', () => {
      const error = failure(() => http.expectOne(`${BASE}/nope`).flush(
        { status: 400, title: 'Bad Request', detail: 'Invalid rubric definition', errors: ['semver: must not be blank'] },
        { status: 400, statusText: 'Bad Request' }));

      expect(error.message).toBe('Invalid rubric definition');
      expect(error.errors).toEqual(['semver: must not be blank']);
      expect(error.notFound).toBeFalse();
    });

    it('says the status when the answer is not the service\'s envelope', () => {
      const error = failure(() => http.expectOne(`${BASE}/nope`).flush('<html>', { status: 500, statusText: 'Server Error' }));

      expect(error.message).toBe('The Validation service returned an error (500).');
      expect(error.status).toBe(500);
      expect(error.unreachable).toBeFalse();
    });

    it('says the service could not be reached when admin-bff answers 502 or 504, in place of admin-bff\'s own text', () => {
      const bff = { title: 'Bad Gateway', status: 502, detail: 'An error occured in our API. Please use the trace id when requesting assistance.' };
      for (const status of [502, 504]) {
        const error = failure(() => http.expectOne(`${BASE}/nope`).flush({ ...bff, status }, { status, statusText: 'Gateway' }));
        expect(error.message).withContext(String(status)).toBe('The Validation service could not be reached. Try again in a moment.');
        expect(error.unreachable).withContext(String(status)).toBeTrue();
      }
    });

    it('keeps the service\'s own message on a 503: the service answers it itself, e.g. while a check test is busy', () => {
      const error = failure(() => http.expectOne(`${BASE}/nope`).flush({ detail: 'Another check test is running. Try again shortly.' }, { status: 503, statusText: 'Service Unavailable' }));

      expect(error.message).toBe('Another check test is running. Try again shortly.');
      expect(error.unreachable).toBeFalse();
    });

    it('says the service could not be reached when there is no answer at all', () => {
      const error = failure(() => http.expectOne(`${BASE}/nope`).error(new ProgressEvent('error')));

      expect(error.message).toBe('The Validation service could not be reached. Try again in a moment.');
      expect(error.status).toBe(0);
      expect(error.unreachable).toBeTrue();
    });

    it('fails when a successful answer has no data', () => {
      const error = failure(() => http.expectOne(`${BASE}/nope`).flush({ status: 200, message: 'OK', timestamp: 't' }));

      expect(error.message).toBe('The Validation service returned no data.');
    });
  });

  describe('testChecks', () => {
    it('posts the checks, the policy and the sample text, and answers in a dry run shape', () => {
      let run: IRubricRunResult | undefined;
      const checks = [{ id: 'name', type: 'COMPLETENESS' }, { id: 'vs', type: 'VALUESET' }] as IRubricCheck[];
      service.testChecks(checks, { type: 'piqi-check-status' }, '{"resourceType":"Patient"}').subscribe(r => run = r);

      const request = http.expectOne(`${BASE}/$test-checks`);
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toEqual({ checks, scoringPolicy: { type: 'piqi-check-status' }, bundle: '{"resourceType":"Patient"}' });
      request.flush({ success: true, data: {
        status: 'UNACCEPTABLE', score: { interpretation: 'UNACCEPTABLE', byCheck: { name: 'UNACCEPTABLE' } },
        results: [
          { checkId: 'name', outcome: 'FAIL', durationMs: 3, findings: [{ severity: 'ERROR', message: 'no name' }] },
          { checkId: 'vs', outcome: 'SKIPPED', durationMs: 1, children: [{ checkId: 'c1', outcome: 'SKIPPED', durationMs: 1, findings: [{ severity: 'INFORMATION', message: 'unresolved' }] }] }
        ]
      } });

      expect(run?.status).toBe('UNACCEPTABLE');
      expect(run?.score?.byCheck).toEqual({ name: 'UNACCEPTABLE', vs: 'INCONCLUSIVE' });
      expect(run?.findings?.map(f => [f.checkId, f.message])).toEqual([['name', 'no name'], ['vs', 'unresolved']]);
      expect(run?.trace?.checkDurationsMs).toEqual({ name: 3, vs: 1 });
    });
  });
});
