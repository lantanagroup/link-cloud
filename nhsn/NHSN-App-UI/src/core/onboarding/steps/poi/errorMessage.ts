import {REQUIRED_CODE, TASK_ERROR} from '../../tasks/taskCheck';
import {FREQUENCY_PART, frequencyPartPath, POI_FIELD} from './constants';

const LIST_ID_ERROR_KEYS: Readonly<Record<string, string>> = {
  [REQUIRED_CODE]: 'poi.errors.idRequired',
  [TASK_ERROR.invalidFhirId]: 'poi.errors.idInvalid',
  [TASK_ERROR.tooLong]: 'poi.errors.idTooLong',
  [TASK_ERROR.duplicateRow]: 'poi.errors.idDuplicate'
};

const FREQUENCY_ERROR_KEYS: Readonly<Record<string, Readonly<Record<string, string>>>> = {
  [POI_FIELD.FREQUENCY]: {
    [REQUIRED_CODE]: 'poi.errors.frequencyRequired',
    [TASK_ERROR.invalidDuration]: 'poi.errors.frequencyInvalid',
    [TASK_ERROR.outOfRange]: 'poi.errors.frequencyRange'
  },
  [frequencyPartPath(FREQUENCY_PART.HOURS)]: {
    [REQUIRED_CODE]: 'poi.errors.hoursRequired',
    [TASK_ERROR.outOfRange]: 'poi.errors.hoursRange'
  },
  [frequencyPartPath(FREQUENCY_PART.MINUTES)]: {
    [REQUIRED_CODE]: 'poi.errors.minutesRequired',
    [TASK_ERROR.outOfRange]: 'poi.errors.minutesRange'
  }
};

const SFTP_ERROR_KEYS: Readonly<Record<string, Readonly<Record<string, string>>>> = {
  [POI_FIELD.SFTP_HOST]: {
    [REQUIRED_CODE]: 'poi.errors.hostRequired',
    [TASK_ERROR.invalidFormat]: 'poi.errors.hostInvalid',
    [TASK_ERROR.tooLong]: 'poi.errors.hostTooLong'
  },
  [POI_FIELD.SFTP_PORT]: {
    [REQUIRED_CODE]: 'poi.errors.portRequired',
    [TASK_ERROR.invalidFormat]: 'poi.errors.portInvalid',
    [TASK_ERROR.outOfRange]: 'poi.errors.portRange'
  },
  [POI_FIELD.SFTP_DIRECTORY]: {
    [TASK_ERROR.invalidFormat]: 'poi.errors.directoryInvalid',
    [TASK_ERROR.tooLong]: 'poi.errors.directoryTooLong'
  }
};

export function poiErrorKey(path: string, code: string): string | undefined {
  return path.startsWith(`${POI_FIELD.LIST_IDS}.`)
    ? LIST_ID_ERROR_KEYS[code]
    : (SFTP_ERROR_KEYS[path] ?? FREQUENCY_ERROR_KEYS[path])?.[code];
}
