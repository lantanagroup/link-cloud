import type {CensusListKey, CensusPullResponse, OnboardingTaskDetail, PoiTaskValues} from '../../../api/contracts';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {censusFrequencyMinutes} from '../../tasks/rules';
import {POI_TASK, STALE_PULL_KEY} from './constants';

export interface PullOutcome {
  valuesKey: string;
  pulledOn: string;
  allListsFound: boolean;
  failedListKey?: CensusListKey;
  counts?: Partial<Record<CensusListKey, number>>;
  requestFailed?: boolean;
}

/** The pull depends on the six ids in slot order and the frequency in minutes, as in the BFF. */
export function pullKey(values: PoiTaskValues): string {
  const ids = CENSUS_LIST_KEYS.map(key => (values.patientListIds?.[key] ?? '').trim());
  return JSON.stringify([ids, censusFrequencyMinutes(values.acquisitionFrequency ?? '')]);
}

export function initialPullOutcome(task: OnboardingTaskDetail<typeof POI_TASK>): PullOutcome | null {
  const pull = task.evidence.censusPull;
  if (!pull) {
    return null;
  }
  return {
    valuesKey: pull.isCurrent ? pullKey(task.values) : STALE_PULL_KEY,
    pulledOn: pull.pulledOn,
    allListsFound: pull.allListsFound,
    failedListKey: pull.failedListKey
  };
}

export function outcomeFromResponse(response: CensusPullResponse, valuesKey: string, pulledOn: string): PullOutcome {
  return {
    valuesKey,
    pulledOn,
    allListsFound: response.allListsFound,
    failedListKey: response.failedListKey,
    counts: Object.fromEntries(response.lists.filter(list => list.found).map(list => [list.listKey, list.patientCount ?? 0]))
  };
}

export function totalPatients(outcome: PullOutcome): number | undefined {
  return outcome.counts ? Object.values(outcome.counts).reduce((sum, count) => sum + count, 0) : undefined;
}

export function emptyListKeys(outcome: PullOutcome): CensusListKey[] {
  return CENSUS_LIST_KEYS.filter(key => outcome.counts?.[key] === 0);
}
