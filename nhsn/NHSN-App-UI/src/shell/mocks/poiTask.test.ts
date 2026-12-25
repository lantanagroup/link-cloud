import {beforeEach, describe, expect, it} from 'vitest';
import type {PoiTaskValues} from '../../core/api/contracts';
import {HTTP_STATUS, HttpError} from '../../core/api/http';
import {CENSUS_LIST_KEYS} from '../../core/shared/censusConstants';
import {MockApiClient} from './MockApiClient';
import {
  MOCK_EMPTY_LIST_ID,
  MOCK_LIST_PATIENT_COUNT,
  MOCK_MISSING_LIST_ID,
  mockCensusPull,
  mockPoiEvidence,
  mockPoiStatus,
  type MockCensusReview
} from './poiTask';

const idsWith = (overrides: Partial<Record<(typeof CENSUS_LIST_KEYS)[number], string>> = {}): PoiTaskValues => ({
  patientListIds: Object.fromEntries(CENSUS_LIST_KEYS.map((key, index) => [key, overrides[key] ?? `LIST-${index + 1}`])),
  acquisitionFrequency: 'PT1H0M'
});

describe('mockCensusPull', () => {
  it('finds every list and counts the same patients on each', () => {
    const {pull, lists} = mockCensusPull(idsWith());

    expect(pull.allListsFound).toBe(true);
    expect(lists.every(list => list.found && list.patientCount === MOCK_LIST_PATIENT_COUNT)).toBe(true);
  });

  it('reports the list whose id cannot be found', () => {
    const {pull, lists} = mockCensusPull(idsWith({'admit-24-to-48': MOCK_MISSING_LIST_ID}));

    expect(pull.allListsFound).toBe(false);
    expect(pull.failedListKey).toBe('admit-24-to-48');
    expect(lists.find(list => list.listKey === 'admit-24-to-48')?.found).toBe(false);
  });

  it('finds a list with no patients on it', () => {
    const {pull, lists} = mockCensusPull(idsWith({'discharge-gt-48': MOCK_EMPTY_LIST_ID}));

    expect(pull.allListsFound).toBe(true);
    expect(lists.find(list => list.listKey === 'discharge-gt-48')?.patientCount).toBe(0);
  });
});

describe('mockPoiStatus and mockPoiEvidence', () => {
  const values = idsWith();
  const {pull} = mockCensusPull(values);
  const valid = (valuesKey: string): MockCensusReview => ({answer: 'Valid', reviewedOn: pull.pulledOn, valuesKey});

  it('is complete only with a current pull and a current valid answer', () => {
    expect(mockPoiStatus(values, pull, valid(pull.valuesKey))).toBe('Complete');
    expect(mockPoiStatus(values, pull, undefined)).toBe('InProgress');
    expect(mockPoiStatus(values, pull, {...valid(pull.valuesKey), answer: 'DoesNotMatch'})).toBe('InProgress');
    expect(mockPoiStatus(values, undefined, valid(pull.valuesKey))).toBe('InProgress');
  });

  it('is incomplete again once an id changes', () => {
    const edited = idsWith({'admit-lt-24': 'OTHER'});

    expect(mockPoiStatus(edited, pull, valid(pull.valuesKey))).toBe('InProgress');
    expect(mockPoiEvidence(edited, pull, valid(pull.valuesKey))).toMatchObject({censusPull: {isCurrent: false}, censusReview: {isCurrent: false}});
  });

  it('reports nothing before a pull', () => {
    expect(mockPoiEvidence(values, undefined, undefined)).toEqual({});
  });
});

describe('MockApiClient census', () => {
  beforeEach(() => window.localStorage.clear());

  async function saved(client: MockApiClient, values: PoiTaskValues) {
    const {rowVersion} = await client.saveOnboardingTask('Poi', values, null);
    return rowVersion;
  }

  it('keeps the pull and the answer so a reload shows them, and completes the task', async () => {
    const client = new MockApiClient();
    const pulled = await client.pullCensus(await saved(client, idsWith()));
    await client.reviewCensus('Valid', pulled.rowVersion);

    const task = await new MockApiClient().getOnboardingTask('Poi');

    expect(task.status).toBe('Complete');
    expect(task.evidence).toMatchObject({censusPull: {allListsFound: true, isCurrent: true}, censusReview: {answer: 'Valid', isCurrent: true}});
  });

  it('forgets the answer when the lists are read again', async () => {
    const client = new MockApiClient();
    const pulled = await client.pullCensus(await saved(client, idsWith()));
    const reviewed = await client.reviewCensus('Valid', pulled.rowVersion);

    await client.pullCensus(reviewed.rowVersion);

    const task = await client.getOnboardingTask('Poi');
    expect(task.status).toBe('InProgress');
    expect(task.evidence.censusReview).toBeUndefined();
  });

  it('refuses an answer before every list has been found', async () => {
    const client = new MockApiClient();
    const pulled = await client.pullCensus(await saved(client, idsWith({'admit-lt-24': MOCK_MISSING_LIST_ID})));

    await expect(client.reviewCensus('Valid', pulled.rowVersion)).rejects.toMatchObject({status: HTTP_STATUS.conflict});
    await expect(client.reviewCensus('Valid', pulled.rowVersion)).rejects.toBeInstanceOf(HttpError);
  });

  it('pages the patients of the list the saved id names, and none for an empty one', async () => {
    const client = new MockApiClient();
    await saved(client, idsWith({'admit-lt-24': MOCK_EMPTY_LIST_ID}));

    expect((await client.getPatientListPage('admit-lt-24', {page: 1, pageSize: 10})).totalCount).toBe(0);
    expect((await client.getPatientListPage('admit-24-to-48', {page: 1, pageSize: 10})).totalCount).toBe(MOCK_LIST_PATIENT_COUNT);
  });
});
