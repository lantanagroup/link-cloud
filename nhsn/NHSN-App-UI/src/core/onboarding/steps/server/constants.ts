import type {OnboardingTaskKey} from '../../../api/contracts';
import {CHIP_TONE, TASK_IN_PROGRESS, TASK_STATUS} from '../../../shared/appConstants';
import {TASK_STATUS_CHIP} from '../../tasks/constants';
import {LAG_DAYS_MAX, MAX_CONCURRENT_REQUESTS_RANGE, MAX_RETRIES_RANGE} from '../../tasks/rules';
import {INSECURE_URL_CODE, REQUIRED_CODE, SERVER_PAGE_URL_CODE, TASK_ERROR} from '../../tasks/taskCheck';
import type {ErrorMessageKey, HeaderStatus, HeaderStatusInput} from './types';

export const SERVER_STEP = 1;

export const RECOMMENDED = {MAX_CONCURRENT: 5, MAX_RETRIES: 3} as const;

export const SERVER_FIELD = {
  URL: 'fhirServerBaseUrl',
  MAX_CONCURRENT: 'maxConcurrentRequests',
  MAX_RETRIES: 'maxRetries',
  MIN_PULL: 'minAcquisitionPullTime',
  MAX_PULL: 'maxAcquisitionPullTime',
  LAG: 'lagDuration'
} as const;

export const LAG_PART = {DAYS: 'days', HOURS: 'hours', MINUTES: 'minutes'} as const;

export const LAG_PARTS = [LAG_PART.DAYS, LAG_PART.HOURS, LAG_PART.MINUTES] as const;

export function lagPartPath(part: (typeof LAG_PARTS)[number]): string {
  return `${SERVER_FIELD.LAG}.${part}`;
}

export const LAG_DRAFT_KEY_PREFIX = 'nhsn-server-lag:';

export const LAG_LIMITS = {
  [LAG_PART.DAYS]: {min: 0, max: LAG_DAYS_MAX},
  [LAG_PART.HOURS]: {min: 0, max: 23},
  [LAG_PART.MINUTES]: {min: 0, max: 59}
} as const;

export const INVALID_BASE_URL_MESSAGE_KEY = 'fhirServerInfo.messages.invalidBaseUrl';

export const TESTED_AT_FORMAT: Intl.DateTimeFormatOptions = {
  day: 'numeric',
  month: 'short',
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23'
};

/** `en-US` would put the month first. */
export const TESTED_AT_ENGLISH_LOCALE = 'en-GB';

export const SERVER_DEPENDENTS = ['Hsloc', 'Encounter', 'Poi', 'Identity', 'Mrn'] as const satisfies readonly OnboardingTaskKey[];

export const RECHECK = {URL: 'url', SETTINGS: 'settings'} as const;

/** Matches no values: for a test the BFF reports as out of date. */
export const STALE_TEST_KEY = '';

export const PULL_WINDOW = {SET: 'set', NONE: 'none', PARTIAL: 'partial'} as const;

/** Unlisted codes fall back to `tasks.errors.<code>`. */
const SERVER_ERROR_MESSAGES: Record<string, Partial<Record<string, ErrorMessageKey>>> = {
  [SERVER_FIELD.URL]: {
    [REQUIRED_CODE]: {key: 'server.errors.urlRequired'},
    [INSECURE_URL_CODE]: {key: 'server.errors.urlInsecure'},
    [TASK_ERROR.invalidUrl]: {key: 'server.errors.urlInvalid'},
    [SERVER_PAGE_URL_CODE]: {key: 'server.errors.urlServerPage'}
  },
  [SERVER_FIELD.MAX_CONCURRENT]: {
    [REQUIRED_CODE]: {key: 'server.errors.maxConcRequired'},
    [TASK_ERROR.outOfRange]: {key: 'server.errors.maxConcInvalid', values: MAX_CONCURRENT_REQUESTS_RANGE}
  },
  [SERVER_FIELD.MAX_RETRIES]: {
    [TASK_ERROR.outOfRange]: {key: 'server.errors.maxRetriesInvalid', values: MAX_RETRIES_RANGE}
  },
  [SERVER_FIELD.MIN_PULL]: {
    [REQUIRED_CODE]: {key: 'server.errors.minPullRequired'},
    [TASK_ERROR.invalidTime]: {key: 'server.errors.minPullInvalid'}
  },
  [SERVER_FIELD.MAX_PULL]: {
    [REQUIRED_CODE]: {key: 'server.errors.maxPullRequired'},
    [TASK_ERROR.invalidTime]: {key: 'server.errors.maxPullInvalid'},
    [TASK_ERROR.pullTimeOrder]: {key: 'server.errors.maxPullOrder'}
  },
  [SERVER_FIELD.LAG]: {
    [TASK_ERROR.outOfRange]: {key: 'server.errors.lagTooLong'}
  },
  [lagPartPath(LAG_PART.DAYS)]: {
    [REQUIRED_CODE]: {key: 'server.errors.lagDaysRequired'},
    [TASK_ERROR.invalidFormat]: {key: 'server.errors.lagDaysInvalid'},
    [TASK_ERROR.outOfRange]: {key: 'server.errors.lagTooLong'}
  },
  [lagPartPath(LAG_PART.HOURS)]: {
    [REQUIRED_CODE]: {key: 'server.errors.lagHoursRequired'},
    [TASK_ERROR.outOfRange]: {key: 'server.errors.lagPartInvalid', values: LAG_LIMITS[LAG_PART.HOURS]}
  },
  [lagPartPath(LAG_PART.MINUTES)]: {
    [REQUIRED_CODE]: {key: 'server.errors.lagMinutesRequired'},
    [TASK_ERROR.outOfRange]: {key: 'server.errors.lagPartInvalid', values: LAG_LIMITS[LAG_PART.MINUTES]}
  }
};

export function serverErrorMessage(path: string, code: string): ErrorMessageKey | undefined {
  return SERVER_ERROR_MESSAGES[path]?.[code];
}

export function headerStatus({taskStatus, edited, ready, errorCount}: HeaderStatusInput): HeaderStatus {
  if (edited) {
    return ready
      ? {status: TASK_STATUS.PROGRESS, labelKey: 'tasks.status.editing'}
      : {status: TASK_STATUS.ATTENTION, labelKey: 'dashboard.status.attention'};
  }
  if (taskStatus === TASK_IN_PROGRESS && errorCount > 0) {
    return {status: TASK_STATUS.PROGRESS, labelKey: 'tasks.status.errorsToFix', tone: CHIP_TONE.DANGER};
  }
  return TASK_STATUS_CHIP[taskStatus];
}
