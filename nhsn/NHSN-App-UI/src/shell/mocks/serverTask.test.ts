import {beforeEach, describe, expect, it} from 'vitest';
import type {ServerTaskValues} from '../../core/api/contracts';
import {connectionKey} from '../../core/onboarding/steps/server/connection';
import {MockApiClient} from './MockApiClient';
import {mockServerEvidence, mockServerStatus, type MockConnectionTest} from './serverTask';

const READY: ServerTaskValues = {
  fhirServerBaseUrl: 'https://fhir.example.org/R4',
  maxConcurrentRequests: 5,
  authAcknowledged: true
};

const passed = (values: ServerTaskValues, success = true): MockConnectionTest => ({
  success,
  testedOn: '2026-12-18T09:00:00Z',
  valuesKey: connectionKey(values)
});

describe('mockServerStatus', () => {
  it('is Complete only with valid values and a passing test on this base URL', () => {
    expect(mockServerStatus(READY, passed(READY))).toBe('Complete');
    expect(mockServerStatus(READY, undefined)).toBe('InProgress');
    expect(mockServerStatus(READY, passed(READY, false))).toBe('InProgress');
    expect(mockServerStatus({...READY, maxRetries: 2}, passed(READY))).toBe('Complete');
  });

  it('keeps the test current when only the authentication tick changes', () => {
    expect(mockServerEvidence({...READY, authAcknowledged: false}, passed(READY)).connectionTest?.isCurrent).toBe(true);
    expect(mockServerEvidence({...READY, fhirServerBaseUrl: 'https://other.example.org/R4'}, passed(READY)).connectionTest?.isCurrent).toBe(false);
  });
});

describe('MockApiClient Server task', () => {
  beforeEach(() => window.localStorage.clear());

  it('completes on the save after a passing test, as the BFF does, then goes back to In Progress with an out-of-date test once the URL changes', async () => {
    const client = new MockApiClient();
    const draft = await client.saveOnboardingTask('Server', READY, null);
    expect(draft.tasks.find(task => task.key === 'Server')?.status).toBe('InProgress');

    const tested = await client.testServerConnection(draft.rowVersion);
    expect(tested.tasks.find(task => task.key === 'Server')?.status).toBe('InProgress');
    const completed = await client.saveOnboardingTask('Server', READY, tested.rowVersion);
    expect(completed.tasks.find(task => task.key === 'Server')?.status).toBe('Complete');
    expect((await client.getOnboardingTask('Server')).evidence.connectionTest?.isCurrent).toBe(true);

    const edited = await client.saveOnboardingTask('Server', {...READY, fhirServerBaseUrl: 'https://other.example.org/R4'}, completed.rowVersion);
    expect(edited.tasks.find(task => task.key === 'Server')?.status).toBe('InProgress');
    expect((await client.getOnboardingTask('Server')).evidence.connectionTest?.isCurrent).toBe(false);

    const undone = await client.saveOnboardingTask('Server', READY, edited.rowVersion);
    expect(undone.tasks.find(task => task.key === 'Server')?.status).toBe('Complete');
  });
});
