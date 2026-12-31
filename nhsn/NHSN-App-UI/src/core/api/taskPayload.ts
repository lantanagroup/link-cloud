import {ENCOUNTER_TASK} from '../shared/appConstants';
import type {AutoSavedTaskKey, EncounterTaskValues, TaskValuesByKey} from './contracts';

/** The body of a task save: the form's values without the fields only the UI uses. */
export function taskPayload<K extends AutoSavedTaskKey>(task: K, values: TaskValuesByKey[K]): object {
  if (task !== ENCOUNTER_TASK) {
    return values;
  }
  const {systemIds: _systemIds, mappings, ...rest} = values as EncounterTaskValues;
  return {...rest, mappings: mappings?.map(({systemId: _systemId, ...row}) => row)};
}
