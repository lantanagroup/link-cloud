import {describe, expect, it} from 'vitest';
import type {OnboardingTaskDetail, TaskEvidence} from '../../../api/contracts';
import {taskSummary} from './summary';

const TESTED_ON = '2026-12-01T10:00:00Z';

function detail(values: unknown, evidence: TaskEvidence = {}, status: OnboardingTaskDetail['status'] = 'InProgress'): OnboardingTaskDetail {
  return {key: 'Facility', status, rowVersion: 'AAAA', values, evidence} as OnboardingTaskDetail;
}

describe('taskSummary', () => {
  it('says what each task asks for while it is not loaded', () => {
    expect(taskSummary('facility', undefined)).toEqual({key: 'dashboard.summary.facility'});
    expect(taskSummary('server', undefined)).toEqual({key: 'dashboard.summary.server'});
    expect(taskSummary('poi', undefined)).toEqual({key: 'dashboard.summary.poi'});
    expect(taskSummary('test', undefined)).toEqual({key: 'dashboard.summary.test'});
  });

  it('names the vendor and the time zone, with spaces for underscores', () => {
    expect(taskSummary('facility', detail({timeZone: 'America/New_York', vendor: 'Cerner'}))).toEqual({
      key: 'dashboard.summary.facilityVendor',
      values: {vendor: 'Cerner', zone: 'America/New York'}
    });
    expect(taskSummary('facility', detail({timeZone: 'America/Chicago'}))).toEqual({
      key: 'dashboard.summary.facilityZone',
      values: {zone: 'America/Chicago'}
    });
  });

  it('counts a connection test only while it passed for the saved values', () => {
    const url = {fhirServerBaseUrl: 'https://fhir.example.org'};
    expect(taskSummary('server', detail(url, {connectionTest: {success: true, testedOn: TESTED_ON, isCurrent: true}}))).toEqual({
      key: 'dashboard.summary.serverTested',
      values: {date: new Date(TESTED_ON)}
    });
    expect(taskSummary('server', detail(url, {connectionTest: {success: true, testedOn: TESTED_ON, isCurrent: false}}))).toEqual({
      key: 'dashboard.summary.serverReady'
    });
  });

  it('counts mapped rows out of the rows started', () => {
    const mappings = [{sourceCode: 'ICU', hslocCode: '1025-6'}, {sourceCode: 'ED'}, {sourceCode: ' ', hslocCode: ''}];
    expect(taskSummary('hsloc', detail({mappings}))).toEqual({key: 'dashboard.summary.hslocMapped', values: {mapped: 1, total: 2}});
    expect(taskSummary('encounter', detail({mappings: [{code: 'IP'}, {}]}))).toEqual({key: 'dashboard.summary.encounterCodes', values: {count: 1}});
  });

  it('counts list ids until the census is pulled and reviewed as valid', () => {
    const values = {patientListIds: {'admit-lt-24': 'a', 'admit-gt-48': ' '}};
    expect(taskSummary('poi', detail(values))).toEqual({key: 'dashboard.summary.poiIds', values: {count: 1, total: 6}});
    const evidence: TaskEvidence = {
      censusPull: {allListsFound: true, pulledOn: TESTED_ON, isCurrent: true},
      censusReview: {answer: 'Valid', reviewedOn: TESTED_ON, isCurrent: true}
    };
    expect(taskSummary('poi', detail(values, evidence))).toEqual({key: 'dashboard.summary.poiValid', values: {total: 6}});
  });

  it('describes the identity answer', () => {
    expect(taskSummary('identity', detail({hasMultipleFacilities: false}))).toEqual({key: 'dashboard.summary.identityOne'});
    expect(taskSummary('identity', detail({hasMultipleFacilities: true, method: 'managing-org', managingOrganizationIds: ['org-1', 'org-2']}))).toEqual({
      key: 'dashboard.summary.identityOrgs',
      values: {count: 2}
    });
    expect(taskSummary('identity', detail({hasMultipleFacilities: true, method: 'custom-fhir-path'}))).toEqual({key: 'dashboard.summary.identitySeveral'});
  });

  it('says the MRN rules are set once the task is complete', () => {
    expect(taskSummary('mrn', detail({}, {}, 'Complete'))).toEqual({key: 'dashboard.summary.mrnSet'});
    expect(taskSummary('mrn', detail({}))).toEqual({key: 'dashboard.summary.mrn'});
  });
});
