import type {EncounterTaskRow, OnboardingTaskKey} from '../../../api/contracts';
import {REQUIRED_CODE, rowField, TASK_ERROR} from '../../tasks/taskCheck';
import type {ErrorMessageKey} from './types';

export const ENCOUNTER_STEP = 2;

export const SYSTEM_ID_PREFIX = 'system-';

/** The position of the first code system, which the task always needs. */
export const FIRST_GROUP = 0;

export const ENCOUNTER_FIELD = {
  SYSTEMS: 'codeSystems',
  MAPPINGS: 'mappings',
  SYSTEM: 'system',
  CODE: 'code',
  DISPLAY: 'display',
  TARGET: 'encounterType'
} as const;

export const CODE_SYSTEM = {
  ALL: 'all',
  CPT: 'CPT',
  SNOMED: 'SNOMED'
} as const;

/** The reference codes are searched on the server, at least `MIN_LENGTH` characters at a time. */
export const CODE_SEARCH = {
  PAGE_SIZE: 10,
  REFERENCE_PAGE_SIZE: 25,
  MIN_LENGTH: 3,
  DEBOUNCE_MS: 300,
  FIRST_PAGE: 1
} as const;

const SNOMED_URL_PART = 'snomed';
const CPT_URL_PARTS = ['cpt', 'ama-assn'];

/** The system label the screen shows: CPT or SNOMED from the code system URL, else the URL itself. */
export function systemLabel(system: string): string {
  const lower = system.toLowerCase();
  if (lower.includes(SNOMED_URL_PART)) {
    return CODE_SYSTEM.SNOMED;
  }
  return CPT_URL_PARTS.some(part => lower.includes(part)) ? CODE_SYSTEM.CPT : system;
}

export const ENCOUNTER_DEPENDENTS = ['Test'] as const satisfies readonly OnboardingTaskKey[];

export const ADD_SYSTEM_NOTE_ID = 'nhsn-link-encounter-add-system-note';

/** Joins the reference code system and code in a row's `encounterType`. */
export const TARGET_SEPARATOR = '|';

export function systemPath(group: number): string {
  return `${ENCOUNTER_FIELD.SYSTEMS}[${group}]`;
}

export function rowPath(index: number): string {
  return `${ENCOUNTER_FIELD.MAPPINGS}[${index}]`;
}

export function cellPath(index: number, field: string): string {
  return rowField(ENCOUNTER_FIELD.MAPPINGS, index, field);
}

const SYSTEM_ERRORS: Partial<Record<string, ErrorMessageKey>> = {
  [REQUIRED_CODE]: {key: 'mapEncounterCodes.errors.systemRequired'},
  [TASK_ERROR.invalidUrl]: {key: 'mapEncounterCodes.errors.systemInvalid'},
  [TASK_ERROR.duplicateRow]: {key: 'mapEncounterCodes.errors.systemDuplicate'}
};

const CODE_ERRORS: Partial<Record<string, ErrorMessageKey>> = {
  [REQUIRED_CODE]: {key: 'mapEncounterCodes.errors.codeRequired'},
  [TASK_ERROR.duplicateRow]: {key: 'mapEncounterCodes.errors.duplicate'}
};

const TARGET_ERRORS: Partial<Record<string, ErrorMessageKey>> = {
  [REQUIRED_CODE]: {key: 'mapEncounterCodes.errors.targetRequired'}
};

const SYSTEM_PATH = /^codeSystems\[\d+\]$/;
const CODE_PATH = /^mappings\[(\d+)\]\.code$/;
const TARGET_PATH = /^mappings\[\d+\]\.encounterType$/;

/** Unlisted codes fall back to `tasks.errors.<code>`. `mappings` names the code a duplicate error is about. */
export function encounterErrorMessage(path: string, code: string, mappings: readonly EncounterTaskRow[] = []): ErrorMessageKey | undefined {
  if (path === ENCOUNTER_FIELD.MAPPINGS && code === REQUIRED_CODE) {
    return {key: 'mapEncounterCodes.errors.mappingsRequired'};
  }
  if (SYSTEM_PATH.test(path)) {
    return SYSTEM_ERRORS[code];
  }
  const codeCell = CODE_PATH.exec(path);
  if (codeCell) {
    const message = CODE_ERRORS[code];
    return (
      message && {
        ...message,
        values: {code: mappings[Number(codeCell[1])]?.code?.trim() ?? ''}
      }
    );
  }
  return TARGET_PATH.test(path) ? TARGET_ERRORS[code] : undefined;
}
