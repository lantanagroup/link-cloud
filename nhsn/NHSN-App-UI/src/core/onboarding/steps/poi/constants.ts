import type {CensusListKey, CensusPatientSort, CensusReviewAnswer, EhrVendor, OnboardingTaskKey} from '../../../api/contracts';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {CENSUS_FREQUENCY_MINUTES_RANGE} from '../../tasks/rules';

export const MINUTES_PER_HOUR = 60;

export const POI_RESULTS_PAGE_SIZE = 8;

export const POI_RESULT_COLUMN = {ID: 'id', LAST_NAME: 'lastName', FIRST_NAME: 'firstName'} as const;

export const POI_SORT_BY: Record<(typeof POI_RESULT_COLUMN)[keyof typeof POI_RESULT_COLUMN], CensusPatientSort> = {
  id: 'Id',
  lastName: 'LastName',
  firstName: 'FirstName'
};

export const POI_DEFAULT_SORT = {key: POI_RESULT_COLUMN.ID, descending: false};

export const POI_EXPORT_FILE = {PREFIX: 'census-', EXTENSION: '.csv', ALL: 'census-results-all-lists.zip', ALL_FILES: 'census-results-all-files.zip'} as const;

export const CENSUS_ANSWER = {VALID: 'Valid', DOES_NOT_MATCH: 'DoesNotMatch'} as const satisfies Record<string, CensusReviewAnswer>;

export const POI_DEPENDENTS = ['Mrn', 'Test', 'Status'] as const satisfies readonly OnboardingTaskKey[];


export const POI_TASK = 'Poi' as const;

export const POI_STEP = 2;

export const POI_FIELD = {
  LIST_IDS: 'patientListIds',
  FREQUENCY: 'acquisitionFrequency',
  SFTP_HOST: 'sftpHost',
  SFTP_PORT: 'sftpPort',
  SFTP_DIRECTORY: 'sftpRemoteDirectory',
  REMOVE_FILES: 'removeFilesAfterProcessing'
} as const;

export const CERNER_VENDOR = 'Cerner' as const satisfies EhrVendor;

export const SFTP_DEFAULT_PORT = '22';

export const REMOVE_FILES_DEFAULT = true;

export const ROOT_DIRECTORY = '/';

export const CERNER_PREVIEW_PAGE_SIZE = 10;

export const CERNER_PREVIEW_COLUMN = {ID: 'id', LAST_NAME: 'lastName', FIRST_NAME: 'firstName', ADMIT_DATE: 'admitDate'} as const;

export const CERNER_FILE_COLUMN = {NAME: 'fileName', PATIENTS: 'patientCount', STATUS: 'status', PREVIEW: 'preview'} as const;

export const CERNER_INSTRUCTIONS_FILE = 'Cerner_Census_Instructions.pdf';

const DIGITS_ONLY = /^\d+$/;

export function isDigits(value: string): boolean {
  return DIGITS_ONLY.test(value);
}

export const POI_LIST_GROUPS = ['admit', 'discharge'] as const;

export function listIdPath(key: CensusListKey): string {
  return `${POI_FIELD.LIST_IDS}.${key}`;
}

export function listKeysIn(group: (typeof POI_LIST_GROUPS)[number]): CensusListKey[] {
  return CENSUS_LIST_KEYS.filter(key => key.startsWith(group));
}

export const FREQUENCY_PART = {HOURS: 'hours', MINUTES: 'minutes'} as const;

export const FREQUENCY_PARTS = [FREQUENCY_PART.HOURS, FREQUENCY_PART.MINUTES] as const;

export const FREQUENCY_LIMITS = {
  [FREQUENCY_PART.HOURS]: {min: 0, max: CENSUS_FREQUENCY_MINUTES_RANGE.max / MINUTES_PER_HOUR},
  [FREQUENCY_PART.MINUTES]: {min: 0, max: MINUTES_PER_HOUR - 1}
} as const;

export const MINUTES_STEP = 5;

export const FREQUENCY_MESSAGE_VALUES = {
  minMinutes: CENSUS_FREQUENCY_MINUTES_RANGE.min,
  maxHours: FREQUENCY_LIMITS[FREQUENCY_PART.HOURS].max,
  maxMinutes: FREQUENCY_LIMITS[FREQUENCY_PART.MINUTES].max
} as const;

export function frequencyPartPath(part: (typeof FREQUENCY_PARTS)[number]): string {
  return `${POI_FIELD.FREQUENCY}.${part}`;
}

/** Matches no values: for a pull the BFF reports as out of date. */
export const STALE_PULL_KEY = '';
