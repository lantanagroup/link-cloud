import type {PoiTaskValues} from '../../../api/contracts';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {
  CENSUS_FREQUENCY_MINUTES_RANGE,
  censusFrequencyMinutes,
  isFhirId,
  isIntInRange,
  isSftpHost,
  isSftpRemoteDirectory,
  MAX_FHIR_ID_LENGTH,
  MAX_TASK_TEXT_LENGTH,
  SFTP_PORT_RANGE
} from '../../tasks/rules';
import {TASK_ERROR, TaskChecker, trimmed, type TaskCheck} from '../../tasks/taskCheck';
import {CERNER_VENDOR, listIdPath, POI_FIELD} from './constants';

/** Mirrors PoiTaskHandler.Validate. */
export function validatePoi(values: PoiTaskValues): TaskCheck {
  const checker = new TaskChecker();
  if (values.vendor === CERNER_VENDOR) {
    checkSftpLocation(checker, values);
  } else {
    checkPatientLists(checker, values);
  }
  checkFrequency(checker, values.acquisitionFrequency);
  return checker.result();
}

function checkSftpLocation(checker: TaskChecker, values: PoiTaskValues): void {
  const host = checker.requireText(POI_FIELD.SFTP_HOST, values.sftpHost);
  if (host !== null && host.length <= MAX_TASK_TEXT_LENGTH && !isSftpHost(host)) {
    checker.error(POI_FIELD.SFTP_HOST, TASK_ERROR.invalidFormat);
  }

  if (values.sftpPort === undefined) {
    checker.missing(POI_FIELD.SFTP_PORT);
  } else if (!isIntInRange(values.sftpPort, SFTP_PORT_RANGE)) {
    checker.error(POI_FIELD.SFTP_PORT, TASK_ERROR.outOfRange);
  }

  const directory = checker.optionalText(POI_FIELD.SFTP_DIRECTORY, values.sftpRemoteDirectory);
  if (directory !== null && directory.length <= MAX_TASK_TEXT_LENGTH && !isSftpRemoteDirectory(directory)) {
    checker.error(POI_FIELD.SFTP_DIRECTORY, TASK_ERROR.invalidFormat);
  }
}

function checkPatientLists(checker: TaskChecker, values: PoiTaskValues): void {
  const ids = values.patientListIds ?? {};

  for (const key of CENSUS_LIST_KEYS) {
    const id = checker.optionalText(listIdPath(key), ids[key], MAX_FHIR_ID_LENGTH);
    if (id === null) {
      checker.missing(listIdPath(key));
    } else if (id.length <= MAX_FHIR_ID_LENGTH && !isFhirId(id)) {
      checker.error(listIdPath(key), TASK_ERROR.invalidFhirId);
    }
  }

  checker.duplicates(CENSUS_LIST_KEYS, key => trimmed(ids[key]), index => listIdPath(CENSUS_LIST_KEYS[index]));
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
