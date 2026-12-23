import type {ServerTaskValues} from '../../../api/contracts';
import {
  isInsecureUrl,
  isIntInRange,
  isPullTime,
  isPullTimeOrderValid,
  isServerPageUrl,
  isValidFhirServerUrl,
  isValidLagSeconds,
  MAX_CONCURRENT_REQUESTS_RANGE,
  MAX_RETRIES_RANGE,
  MAX_URL_LENGTH,
  parseIsoDurationSeconds
} from '../../tasks/rules';
import {
  INSECURE_URL_CODE,
  SERVER_PAGE_URL_CODE,
  TASK_ERROR,
  TaskChecker,
  trimmed,
  type TaskCheck
} from '../../tasks/taskCheck';
import {SERVER_FIELD} from './constants';

/** Mirrors ServerTaskHandler.Validate, plus two stricter UI-only base URL checks. */
export function validateServer(values: ServerTaskValues): TaskCheck {
  const checker = new TaskChecker();

  const url = checker.requireText(SERVER_FIELD.URL, values.fhirServerBaseUrl, MAX_URL_LENGTH);
  if (url !== null) {
    checkUrl(checker, url);
  }

  checkCount(checker, SERVER_FIELD.MAX_CONCURRENT, values.maxConcurrentRequests, MAX_CONCURRENT_REQUESTS_RANGE, true);
  checkCount(checker, SERVER_FIELD.MAX_RETRIES, values.maxRetries, MAX_RETRIES_RANGE, false);
  checkPullWindow(checker, values);
  checkLag(checker, values.lagDuration);
  return checker.result();
}

function checkUrl(checker: TaskChecker, url: string): void {
  if (isInsecureUrl(url)) {
    checker.error(SERVER_FIELD.URL, INSECURE_URL_CODE);
  } else if (!isValidFhirServerUrl(url)) {
    checker.error(SERVER_FIELD.URL, TASK_ERROR.invalidUrl);
  } else if (isServerPageUrl(url)) {
    checker.error(SERVER_FIELD.URL, SERVER_PAGE_URL_CODE);
  }
}

function checkCount(
  checker: TaskChecker,
  field: string,
  value: number | undefined,
  range: {min: number; max: number},
  required: boolean
): void {
  if (value === undefined) {
    if (required) {
      checker.missing(field);
    }
  } else if (!isIntInRange(value, range)) {
    checker.error(field, TASK_ERROR.outOfRange);
  }
}

/** One time alone is unfinished, not refused. */
function checkPullWindow(checker: TaskChecker, values: ServerTaskValues): void {
  const min = trimmed(values.minAcquisitionPullTime);
  const max = trimmed(values.maxAcquisitionPullTime);

  if (min !== null && !isPullTime(min)) {
    checker.error(SERVER_FIELD.MIN_PULL, TASK_ERROR.invalidTime);
  }
  if (max !== null && !isPullTime(max)) {
    checker.error(SERVER_FIELD.MAX_PULL, TASK_ERROR.invalidTime);
  }

  if ((min === null) !== (max === null)) {
    checker.missing(min === null ? SERVER_FIELD.MIN_PULL : SERVER_FIELD.MAX_PULL);
  } else if (min !== null && max !== null && isPullTime(min) && isPullTime(max) && !isPullTimeOrderValid(min, max)) {
    checker.error(SERVER_FIELD.MAX_PULL, TASK_ERROR.pullTimeOrder);
  }
}

function checkLag(checker: TaskChecker, duration: string | undefined): void {
  const lag = trimmed(duration);
  if (lag === null) {
    return;
  }
  const seconds = parseIsoDurationSeconds(lag);
  if (seconds === null) {
    checker.error(SERVER_FIELD.LAG, TASK_ERROR.invalidDuration);
  } else if (!isValidLagSeconds(seconds)) {
    checker.error(SERVER_FIELD.LAG, TASK_ERROR.outOfRange);
  }
}
