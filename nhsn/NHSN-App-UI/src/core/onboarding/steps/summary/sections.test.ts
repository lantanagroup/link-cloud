import {describe, expect, it} from 'vitest';
import type {OnboardingTaskDetail, ReportDetail, UserInfoResponse} from '../../../api/contracts';
import {TASK_KEY} from '../../../shared/appConstants';
import type {TaskId} from '../../taskSteps';
import {newestFirst, summaryContext, summarySections} from './sections';
import type {SummaryInput} from './types';

const t = (key: string, options?: Record<string, unknown>) => (options ? `${key} ${JSON.stringify(options)}` : key);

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

function detail(values: unknown, evidence: OnboardingTaskDetail['evidence'] = {}): OnboardingTaskDetail {
  return {key: 'Facility', status: 'InProgress', rowVersion: null, values, evidence} as OnboardingTaskDetail;
}

function input(details: Partial<Record<TaskId, OnboardingTaskDetail>>, extra: Partial<SummaryInput> = {}): SummaryInput {
  return {user: USER, details: new Map(Object.entries(details) as Array<[TaskId, OnboardingTaskDetail]>), ...extra};
}

function section(value: SummaryInput, task: TaskId) {
  const found = summarySections(value, t).find(item => item.task === task);
  if (!found) {
    throw new Error(`No section for ${task}`);
  }
  return found;
}

function valueOf(value: SummaryInput, task: TaskId, label: string) {
  return section(value, task).rows.find(row => row.label === `configSummary.fields.${label}`)?.value;
}

describe('summarySections', () => {
  it('lists the cards in task order, with no card for Status', () => {
    expect(summarySections(input({}), t).map(item => item.task)).toEqual(['facility', 'server', 'hsloc', 'encounter', 'poi', 'identity', 'mrn', 'test']);
  });

  it('leaves an answer unset until the task has a value for it', () => {
    const facility = section(input({}), TASK_KEY.FACILITY);
    expect(facility.rows.map(row => row.value)).toEqual(['Test Facility', 'Epic', undefined]);
    expect(section(input({}), TASK_KEY.IDENTITY).rows.map(row => row.value)).toEqual([undefined]);
  });

  it('names the time zone as the time zone list does, falling back to its id', () => {
    const facility = {[TASK_KEY.FACILITY]: detail({timeZone: 'America/New_York'})};
    expect(valueOf(input(facility), TASK_KEY.FACILITY, 'timeZone')).toBe('America/New_York');
    expect(
      valueOf(input(facility, {timeZones: [{id: 'America/New_York', displayName: 'America/New York (UTC-5)'}]}), TASK_KEY.FACILITY, 'timeZone')
    ).toBe('America/New York (UTC-5)');
  });

  it('shows the Org IDs only for a facility that shares its FHIR server and uses no custom path', () => {
    const shared = input({[TASK_KEY.IDENTITY]: detail({hasMultipleFacilities: true, method: 'location-identifier', locationIdentifiers: [{system: 'urn:sys', code: 'A1'}]})});
    expect(valueOf(shared, TASK_KEY.IDENTITY, 'multipleFacilities')).toBe('configSummary.yes');
    expect(valueOf(shared, TASK_KEY.IDENTITY, 'customPath')).toBe('configSummary.no');
    expect(section(shared, TASK_KEY.IDENTITY).tables[0].rows).toEqual([{system: 'urn:sys', code: 'A1'}]);

    const custom = input({[TASK_KEY.IDENTITY]: detail({hasMultipleFacilities: true, method: 'custom-fhir-path', customFhirPath: 'Encounter.location'})});
    expect(valueOf(custom, TASK_KEY.IDENTITY, 'fhirPath')).toBe('Encounter.location');
    expect(section(custom, TASK_KEY.IDENTITY).tables).toEqual([]);
  });

  it('spells out the lag and the connection test result', () => {
    const server = (evidence: OnboardingTaskDetail['evidence']) =>
      input({[TASK_KEY.SERVER]: detail({maxRetries: 3, lagDuration: 'P1DT2H30M'}, evidence)});
    expect(valueOf(server({}), TASK_KEY.SERVER, 'maxRetries')).toBe('3');
    expect(valueOf(server({}), TASK_KEY.SERVER, 'lag')).toBe('configSummary.fields.lagValue {"days":1,"hours":2,"minutes":30}');
    expect(valueOf(server({}), TASK_KEY.SERVER, 'connection')).toBeUndefined();
    expect(valueOf(server({connectionTest: {success: false, testedOn: '2026-01-01', isCurrent: true}}), TASK_KEY.SERVER, 'connection')).toBe(
      'configSummary.fields.connectionFailed'
    );
    expect(valueOf(server({connectionTest: {success: true, testedOn: '2026-01-01', isCurrent: false}}), TASK_KEY.SERVER, 'connection')).toBe(
      'configSummary.fields.connectionStale'
    );
  });

  it('keeps only HSLOC rows with something entered', () => {
    const value = input({[TASK_KEY.HSLOC]: detail({mappings: [{sourceCode: '3W', hslocCode: '1060-3'}, {sourceCode: ' '}]})});
    expect(section(value, TASK_KEY.HSLOC).tables[0].rows).toEqual([{code: '3W', system: undefined, value: undefined, hsloc: '1060-3'}]);
  });

  it('groups encounter mappings by code system, numbering the groups when there are several', () => {
    const value = input({
      [TASK_KEY.ENCOUNTER]: detail({
        mappings: [
          {system: 'urn:a', code: 'INPT', encounterType: '32485007'},
          {system: 'urn:b', code: 'EMER', encounterType: '4525004'}
        ]
      })
    });
    const tables = section(value, TASK_KEY.ENCOUNTER).tables;
    expect(tables.map(item => item.title)).toEqual([
      'configSummary.fields.encounterSystemNumbered {"n":1,"system":"urn:a","interpolation":{"escapeValue":false}}',
      'configSummary.fields.encounterSystemNumbered {"n":2,"system":"urn:b","interpolation":{"escapeValue":false}}'
    ]);
    expect(tables[1].rows).toEqual([{code: 'EMER', standard: '4525004'}]);
  });

  it('shows one empty encounter table when no mappings are saved', () => {
    const tables = section(input({}), TASK_KEY.ENCOUNTER).tables;
    expect(tables.map(item => item.title)).toEqual([
      'configSummary.fields.encounterSystem {"system":"configSummary.notSet","interpolation":{"escapeValue":false}}'
    ]);
    expect(tables[0].rows).toEqual([]);
  });

  it('shows the identity table for the method chosen', () => {
    const tablesFor = (values: unknown) => section(input({[TASK_KEY.IDENTITY]: detail(values)}), TASK_KEY.IDENTITY).tables;

    const orgs = tablesFor({hasMultipleFacilities: true, method: 'managing-org', managingOrganizationIds: ['ORG-1', ' ']});
    expect(orgs.map(item => item.title)).toEqual(['configSummary.fields.managingOrgIds']);
    expect(orgs[0].rows).toEqual([{id: 'ORG-1'}]);

    const types = tablesFor({hasMultipleFacilities: true, method: 'location-type', locationTypes: [{code: 'ICU', alias: 'Intensive care'}]});
    expect(types.map(item => item.title)).toEqual(['configSummary.fields.locationTypes']);
    expect(types[0].rows).toEqual([{code: 'ICU', alias: 'Intensive care'}]);

    const identifiers = tablesFor({hasMultipleFacilities: true, method: 'location-identifier', locationIdentifiers: [{system: 'urn:org', code: 'A1'}]});
    expect(identifiers.map(item => item.title)).toEqual(['configSummary.fields.orgIds']);
    expect(identifiers[0].rows).toEqual([{system: 'urn:org', code: 'A1'}]);

    expect(tablesFor({hasMultipleFacilities: true, method: 'custom-fhir-path', customFhirPath: 'Encounter.serviceProvider'})).toEqual([]);
    expect(tablesFor({hasMultipleFacilities: false, method: 'managing-org', managingOrganizationIds: ['ORG-1']})).toEqual([]);
  });

  it('says the census pull is out of date once a List ID has changed since it ran', () => {
    const value = input({[TASK_KEY.POI]: detail({}, {censusPull: {allListsFound: true, pulledOn: '2026-01-01', isCurrent: false}})});
    expect(valueOf(value, TASK_KEY.POI, 'censusResults')).toBe('configSummary.fields.censusStale');
  });

  it('lists all six census lists with their IDs, and the census check', () => {
    const value = input({
      [TASK_KEY.POI]: detail(
        {patientListIds: {'admit-lt-24': 'L1'}},
        {censusPull: {allListsFound: true, pulledOn: '2026-01-01', isCurrent: true}, censusReview: {answer: 'Valid', reviewedOn: '2026-01-01', isCurrent: true}}
      )
    });
    const poi = section(value, TASK_KEY.POI);
    expect(poi.tables[0].rows).toHaveLength(6);
    expect(poi.tables[0].rows[0]).toEqual({list: 'configSummary.fields.lists.admit-lt-24', id: 'L1'});
    expect(valueOf(value, TASK_KEY.POI, 'censusResults')).toBe('configSummary.fields.censusAllFound {"total":6}');
    expect(valueOf(value, TASK_KEY.POI, 'censusValid')).toBe('configSummary.yes');
  });

  it('asks for the MRN term only when the identifier is not called the MRN', () => {
    const called = input({[TASK_KEY.MRN]: detail({isCalledMrn: true})});
    expect(valueOf(called, TASK_KEY.MRN, 'mrnTerm')).toBeUndefined();
    expect(section(called, TASK_KEY.MRN).rows.some(row => row.label === 'configSummary.fields.mrnTerm')).toBe(false);

    const other = input({[TASK_KEY.MRN]: detail({isCalledMrn: false, otherTermUsed: 'Patient number', sampleSource: 'Census'})});
    expect(valueOf(other, TASK_KEY.MRN, 'mrnTerm')).toBe('Patient number');
    expect(valueOf(other, TASK_KEY.MRN, 'mrnSource')).toBe('configSummary.fields.mrnSources.Census');
  });
});

describe('summaryContext', () => {
  it('joins the facility, its EHR and its time zone, skipping what is not set', () => {
    expect(summaryContext(input({}))).toBe('Test Facility, Epic');
    expect(summaryContext(input({[TASK_KEY.FACILITY]: detail({timeZone: 'America/New_York'})}))).toBe('Test Facility, Epic, America/New York');
  });
});

describe('newestFirst', () => {
  it('orders reports by creation, newest first', () => {
    const report = (reportId: string, createDate: string) => ({reportId, createDate}) as ReportDetail;
    expect(newestFirst([report('a', '2026-01-01'), report('b', '2026-03-01')]).map(item => item.reportId)).toEqual(['b', 'a']);
  });
});
