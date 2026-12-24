import {REQUIRED_CODE, TASK_ERROR} from '../../tasks/taskCheck';
import {POI_FIELD} from './constants';

const LIST_ID_ERROR_KEYS: Readonly<Record<string, string>> = {
  [REQUIRED_CODE]: 'poi.errors.idRequired',
  [TASK_ERROR.invalidFhirId]: 'poi.errors.idInvalid',
  [TASK_ERROR.tooLong]: 'poi.errors.idTooLong',
  [TASK_ERROR.duplicateRow]: 'poi.errors.idDuplicate'
};

export function poiErrorKey(path: string, code: string): string | undefined {
  return path.startsWith(`${POI_FIELD.LIST_IDS}.`) ? LIST_ID_ERROR_KEYS[code] : undefined;
}
