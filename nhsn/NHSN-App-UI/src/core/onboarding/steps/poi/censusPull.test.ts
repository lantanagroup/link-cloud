import {describe, expect, it} from 'vitest';
import type {CensusPullResponse, OnboardingTaskDetail, PoiTaskValues} from '../../../api/contracts';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {emptyListKeys, initialPullOutcome, outcomeFromResponse, pullKey, totalPatients} from './censusPull';
import {POI_TASK, STALE_PULL_KEY} from './constants';

const IDS = Object.fromEntries(CENSUS_LIST_KEYS.map((key, index) => [key, `L${index + 1}`]));
const VALUES: PoiTaskValues = {patientListIds: IDS, acquisitionFrequency: 'PT1H30M'};

function task(censusPull?: OnboardingTaskDetail<typeof POI_TASK>['evidence']['censusPull']): OnboardingTaskDetail<typeof POI_TASK> {
  return {key: POI_TASK, status: 'InProgress', rowVersion: 'v1', values: VALUES, evidence: {censusPull}};
}

const response = (counts: Array<number | null>): CensusPullResponse => ({
  rowVersion: 'v2',
  tasks: [],
  allListsFound: counts.every(count => count !== null),
  lists: CENSUS_LIST_KEYS.map((listKey, index) => ({listKey, found: counts[index] !== null, patientCount: counts[index] ?? undefined}))
});

describe('pullKey', () => {
  it('ignores spaces around ids and writes the same frequency one way', () => {
    const spaced = {patientListIds: {...IDS, 'admit-lt-24': '  L1 '}, acquisitionFrequency: 'PT0H90M'};
    expect(pullKey(spaced)).toBe(pullKey(VALUES));
  });

  it('changes with an id or the frequency', () => {
    expect(pullKey({...VALUES, patientListIds: {...IDS, 'admit-gt-48': 'other'}})).not.toBe(pullKey(VALUES));
    expect(pullKey({...VALUES, acquisitionFrequency: 'PT2H0M'})).not.toBe(pullKey(VALUES));
  });
});

describe('initialPullOutcome', () => {
  it('is empty before any pull', () => {
    expect(initialPullOutcome(task())).toBeNull();
  });

  it('belongs to the saved values while the BFF says the pull is current', () => {
    const outcome = initialPullOutcome(task({allListsFound: true, pulledOn: '2026-12-11T09:44:00Z', isCurrent: true}));
    expect(outcome?.valuesKey).toBe(pullKey(VALUES));
    expect(outcome?.allListsFound).toBe(true);
  });

  it('belongs to no values once the BFF says it is out of date, and keeps the failed list', () => {
    const outcome = initialPullOutcome(
      task({allListsFound: false, failedListKey: 'admit-gt-48', pulledOn: '2026-12-11T09:44:00Z', isCurrent: false})
    );
    expect(outcome?.valuesKey).toBe(STALE_PULL_KEY);
    expect(outcome?.failedListKey).toBe('admit-gt-48');
  });
});

describe('outcomeFromResponse', () => {
  it('counts the patients on every list and names none empty when all have patients', () => {
    const outcome = outcomeFromResponse(response([1, 2, 3, 4, 5, 6]), 'k', 'now');
    expect(totalPatients(outcome)).toBe(21);
    expect(emptyListKeys(outcome)).toEqual([]);
  });

  it('names the lists that returned no patients', () => {
    const outcome = outcomeFromResponse(response([5, 0, 3, 0, 1, 1]), 'k', 'now');
    expect(emptyListKeys(outcome)).toEqual(['admit-24-to-48', 'discharge-lt-24']);
  });

  it('keeps the failed list and counts only the lists found', () => {
    const outcome = outcomeFromResponse({...response([1, null, 1, 1, 1, 1]), failedListKey: 'admit-24-to-48'}, 'k', 'now');
    expect(outcome.allListsFound).toBe(false);
    expect(outcome.failedListKey).toBe('admit-24-to-48');
    expect(totalPatients(outcome)).toBe(5);
  });

  it('has no total when the counts are not known', () => {
    expect(totalPatients({valuesKey: 'k', pulledOn: 'now', allListsFound: true})).toBeUndefined();
  });
});
