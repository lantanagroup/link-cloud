import type {PoiTaskValues} from '../../../api/contracts';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {CENSUS_FREQUENCY_MINUTES_RANGE, censusFrequencyMinutes, isFhirId, isIntInRange} from '../../tasks/rules';
import {TASK_ERROR, TaskChecker, trimmed, type TaskCheck} from '../../tasks/taskCheck';
import {listIdPath, POI_FIELD} from './constants';

/** Mirrors PoiTaskHandler.Validate. */
export function validatePoi(values: PoiTaskValues): TaskCheck {
  const checker = new TaskChecker();
  const ids = values.patientListIds ?? {};

  for (const key of CENSUS_LIST_KEYS) {
    const id = checker.optionalText(listIdPath(key), ids[key]);
    if (id === null) {
      checker.missing(listIdPath(key));
    } else if (!isFhirId(id)) {
      checker.error(listIdPath(key), TASK_ERROR.invalidFhirId);
    }
  }

  checker.duplicates(CENSUS_LIST_KEYS, key => trimmed(ids[key]), index => listIdPath(CENSUS_LIST_KEYS[index]));
  checkFrequency(checker, values.acquisitionFrequency);
  return checker.result();
}

function checkFrequency(checker: TaskChecker, frequency: string | undefined): void {
  const text = checker.requireText(POI_FIELD.FREQUENCY, frequency);
  if (text === null) {
    return;
  }

  const minutes = censusFrequencyMinutes(text);
  if (minutes === null) {
    checker.error(POI_FIELD.FREQUENCY, TASK_ERROR.invalidDuration);
  } else if (!isIntInRange(minutes, CENSUS_FREQUENCY_MINUTES_RANGE)) {
    checker.error(POI_FIELD.FREQUENCY, TASK_ERROR.outOfRange);
  }
}
