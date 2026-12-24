import {REQUIRED_CODE, TASK_ERROR} from '../../tasks/taskCheck';
import {HSLOC_MAPPINGS, HSLOC_ROW_FIELD} from './constants';

/** Row errors worded for the cell they sit under; any other code keeps the shared `tasks.errors` text. */
const ROW_ERROR_KEYS: Readonly<Record<string, Readonly<Record<string, string>>>> = {
  [HSLOC_MAPPINGS]: {
    [REQUIRED_CODE]: 'mapLocationCodes.errors.mappingsRequired'
  },
  [HSLOC_ROW_FIELD.CODE]: {
    [REQUIRED_CODE]: 'mapLocationCodes.errors.codeRequired',
    [TASK_ERROR.duplicateRow]: 'mapLocationCodes.errors.codeDuplicate'
  },
  [HSLOC_ROW_FIELD.SYSTEM]: {
    [REQUIRED_CODE]: 'mapLocationCodes.errors.systemRequired'
  },
  [HSLOC_ROW_FIELD.VALUE]: {
    [REQUIRED_CODE]: 'mapLocationCodes.errors.valueRequired'
  },
  [HSLOC_ROW_FIELD.HSLOC]: {
    [REQUIRED_CODE]: 'mapLocationCodes.errors.hslocRequired',
    [TASK_ERROR.invalidOption]: 'mapLocationCodes.errors.hslocInvalid'
  }
};

/** The translation key for an error at `mappings[3].sourceCode`, or undefined for the shared text. */
export function hslocErrorKey(path: string, code: string): string | undefined {
  const field = path.slice(path.lastIndexOf('.') + 1);
  return ROW_ERROR_KEYS[field]?.[code];
}
