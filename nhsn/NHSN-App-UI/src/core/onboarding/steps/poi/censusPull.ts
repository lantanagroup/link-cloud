import type {CensusListKey, CensusPullResponse, CernerCensusFile, CernerCensusResponse, OnboardingTaskDetail, PoiTaskValues} from '../../../api/contracts';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {censusFrequencyMinutes} from '../../tasks/rules';
import {CERNER_VENDOR, POI_TASK, REMOVE_FILES_DEFAULT, ROOT_DIRECTORY, STALE_PULL_KEY} from './constants';

export interface PullOutcome {
  valuesKey: string;
  pulledOn: string;
  allListsFound: boolean;
  failedListKey?: CensusListKey;
  counts?: Partial<Record<CensusListKey, number>>;
  requestFailed?: boolean;
  files?: CernerCensusFile[];
  fileCount?: number;
  patientCount?: number;
  connectionFailed?: boolean;
  usernameHash?: string;
}

/** The pull depends on the six ids in slot order and the frequency in minutes, or for Cerner the SFTP location and the frequency, as in the BFF. */
export function pullKey(values: PoiTaskValues): string {
  if (values.vendor === CERNER_VENDOR) {
    return JSON.stringify([
      (values.sftpHost ?? '').trim().toLowerCase(),
      values.sftpPort ?? null,
      (values.sftpRemoteDirectory ?? '').trim() || ROOT_DIRECTORY,
      values.removeFilesAfterProcessing ?? REMOVE_FILES_DEFAULT,
      censusFrequencyMinutes(values.acquisitionFrequency ?? '')
    ]);
  }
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
    failedListKey: pull.failedListKey,
    fileCount: pull.fileCount,
    patientCount: pull.patientCount
  };
}

export function outcomeFromCernerResponse(response: CernerCensusResponse, valuesKey: string, pulledOn: string, usernameHash: string): PullOutcome {
  return {
    valuesKey,
    pulledOn,
    allListsFound: response.allFilesRead,
    connectionFailed: !response.result.success,
    files: response.files,
    fileCount: response.files.length,
    patientCount: response.files.reduce((sum, file) => sum + file.patientCount, 0),
    usernameHash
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
