import {REQUIRED_CODE, TASK_ERROR} from '../../tasks/taskCheck';
import {HSLOC_MAPPINGS, HSLOC_ROW_FIELD} from './constants';

const ROW_ERROR_KEYS: Readonly<Record<string, Readonly<Record<string, string>>>> = {
  [HSLOC_MAPPINGS]: {
    [REQUIRED_CODE]: 'mapLocationCodes.errors.mappingsRequired'
  },
  [HSLOC_ROW_FIELD.CODE]: {
    [REQUIRED_CODE]: 'mapLocationCodes.errors.codeRequired',
    [TASK_ERROR.duplicateRow]: 'mapLocationCodes.errors.codeDuplicate'
  },
  [HSLOC_ROW_FIELD.SYSTEM]: {
    [REQUIRED_CODE]: 'mapLocationCodes.errors.systemRequired',
    [TASK_ERROR.invalidUrl]: 'mapLocationCodes.errors.systemInvalid'
  },
  [HSLOC_ROW_FIELD.VALUE]: {
    [REQUIRED_CODE]: 'mapLocationCodes.errors.valueRequired',
    [TASK_ERROR.duplicateRow]: 'mapLocationCodes.errors.identifierDuplicate'
  },
  [HSLOC_ROW_FIELD.HSLOC]: {
    [REQUIRED_CODE]: 'mapLocationCodes.errors.hslocRequired',
    [TASK_ERROR.invalidOption]: 'mapLocationCodes.errors.hslocInvalid'
  }
};

export function hslocErrorKey(path: string, code: string): string | undefined {
  const field = path.slice(path.lastIndexOf('.') + 1);
  return ROW_ERROR_KEYS[field]?.[code];
}
