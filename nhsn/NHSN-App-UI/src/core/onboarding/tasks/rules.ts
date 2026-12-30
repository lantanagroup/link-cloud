// Field rules for task values, mirroring FieldValidationRules on the BFF. The BFF re-checks every
// save, so a rule here that drifts only costs the user a slower error; keep both in step anyway.

export const MAX_TASK_TEXT_LENGTH = 256;
export const MAX_FHIR_ID_LENGTH = 64;
export const MAX_CUSTOM_FHIR_PATH_LENGTH = 2048;
export const MAX_URL_LENGTH = 2048;
export const MAX_TASK_ROWS = 2000;

export const MAX_CONCURRENT_REQUESTS_RANGE = {min: 1, max: 8} as const;
export const MAX_RETRIES_RANGE = {min: 0, max: 10} as const;
export const LAG_DAYS_MAX = 59;
export const CENSUS_FREQUENCY_MINUTES_RANGE = {min: 5, max: 24 * 60} as const;
export const FACILITY_NAME_MAX_LENGTH = 100;
export const SFTP_PORT_RANGE = {min: 1, max: 65535} as const;
export const MAX_SFTP_HOST_LENGTH = 253;

const SECURE_SYSTEM_URL = /^https:\/\/\S+$/i;
const FHIR_ID = /^[A-Za-z0-9.-]{1,64}$/;
const SFTP_HOST = /^(?![^:]*:\d+$)[A-Za-z0-9]([A-Za-z0-9.\-:]*[A-Za-z0-9])?$/;
const PULL_TIME = /^([01]\d|2[0-3]):[0-5]\d$/;
const CENSUS_FREQUENCY = /^PT(\d{1,4})H(\d{1,4})M$/;
const UNSAFE_DISPLAY_TEXT = /[<>\p{Cc}\p{Cf}]/u;
const ISO_DURATION = /^(-)?P(?:(\d+)Y)?(?:(\d+)M)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+(?:\.\d+)?)S)?)?$/;

const SECONDS_PER_MINUTE = 60;
const SECONDS_PER_HOUR = 60 * 60;
const SECONDS_PER_DAY = 24 * 60 * 60;
// XmlConvert.ToTimeSpan, which the BFF parses with, counts a year as 365 days and a month as 30.
const DAYS_PER_YEAR = 365;
const DAYS_PER_MONTH = 30;

/** A code system address: https:// and no spaces. UI-only; the BFF takes any text. */
export function isSecureSystemUrl(value: string): boolean {
  return SECURE_SYSTEM_URL.test(value);
}

export function isFhirId(value: string): boolean {
  return FHIR_ID.test(value);
}

export function isSftpHost(value: string): boolean {
  return value.length <= MAX_SFTP_HOST_LENGTH && SFTP_HOST.test(value);
}

export function isSftpRemoteDirectory(value: string): boolean {
  return value.startsWith('/');
}

export function isSafeDisplayText(value: string): boolean {
  return !UNSAFE_DISPLAY_TEXT.test(value);
}

export function isPullTime(value: string): boolean {
  return PULL_TIME.test(value);
}

/** Both are valid HH:mm, which sorts correctly as plain text. */
export function isPullTimeOrderValid(min: string, max: string): boolean {
  return min < max;
}

export function isIntInRange(value: number, range: {min: number; max: number}): boolean {
  return Number.isInteger(value) && value >= range.min && value <= range.max;
}

/** Minutes in a PT{h}H{m}M census frequency; null when it isn't in that shape. */
export function censusFrequencyMinutes(value: string): number | null {
  const match = CENSUS_FREQUENCY.exec(value.trim());
  return match ? Number(match[1]) * 60 + Number(match[2]) : null;
}

/** Total seconds in an ISO 8601 duration (P1DT2H30M); null when it doesn't parse. */
export function parseIsoDurationSeconds(value: string): number | null {
  const match = ISO_DURATION.exec(value.trim());
  // "P" and "P1DT" carry no component, which XmlConvert rejects.
  if (!match || !match.slice(2).some(Boolean) || value.trim().endsWith('T')) {
    return null;
  }
  const [, sign, years, months, days, hours, minutes, seconds] = match;
  const total =
    (Number(years ?? 0) * DAYS_PER_YEAR + Number(months ?? 0) * DAYS_PER_MONTH + Number(days ?? 0)) * SECONDS_PER_DAY +
    Number(hours ?? 0) * SECONDS_PER_HOUR +
    Number(minutes ?? 0) * SECONDS_PER_MINUTE +
    Number(seconds ?? 0);
  return sign ? -total : total;
}

export function isoDurationParts(value: string): {days: number; hours: number; minutes: number} | null {
  const seconds = parseIsoDurationSeconds(value);
  if (seconds === null || seconds < 0) {
    return null;
  }
  return {
    days: Math.floor(seconds / SECONDS_PER_DAY),
    hours: Math.floor((seconds % SECONDS_PER_DAY) / SECONDS_PER_HOUR),
    minutes: Math.floor((seconds % SECONDS_PER_HOUR) / SECONDS_PER_MINUTE)
  };
}

/** Whole minutes, not negative, under 60 days - what Query Dispatch accepts as a lag. */
export function isValidLagSeconds(seconds: number): boolean {
  return seconds >= 0 && Math.floor(seconds / SECONDS_PER_DAY) <= LAG_DAYS_MAX && seconds % SECONDS_PER_MINUTE === 0;
}

const HTTP_SCHEME = /^https?:\/\//i;
const INSECURE_SCHEME = /^http:\/\//i;
const SERVER_PAGE = /[?#]|\/(Patient|Encounter|metadata|Location|Observation)(\/|$)/i;
// A bracketed IPv6 host is the one place '[' and ']' are allowed, so it is set aside before the check.
const IPV6_AUTHORITY = /^(https?:\/\/(?:[^@/?#]*@)?)\[[0-9A-Fa-f:.]+\]/i;
// RFC 3986 needs these percent-encoded; .NET's IsWellFormedUriString rejects them unescaped.
const UNSAFE_URL_CHARACTERS = /[ <>"{}|\\^`[\]]/;

// A '%' not followed by two hex digits; .NET's IsWellFormedUriString rejects it, the URL constructor does not.
const INVALID_PERCENT_ESCAPE = /%(?![0-9A-Fa-f]{2})/;

function hasUnsafeUrlCharacter(value: string): boolean {
  for (let index = 0; index < value.length; index++) {
    const code = value.charCodeAt(index);
    if (code <= 0x1f || code === 0x7f) {
      return true;
    }
  }
  return UNSAFE_URL_CHARACTERS.test(value);
}

function hasRealDomain(hostname: string): boolean {
  const normalized = hostname.endsWith('.') ? hostname.slice(0, -1) : hostname;
  const labels = normalized.split('.');
  return labels.length >= 2 && labels.every(label => label.length > 0);
}

/** http(s), well formed, and a host that is localhost, an IP literal or a name with two labels. */
export function isValidFhirServerUrl(value: string): boolean {
  if (
    !HTTP_SCHEME.test(value) ||
    INVALID_PERCENT_ESCAPE.test(value) ||
    hasUnsafeUrlCharacter(value.replace(IPV6_AUTHORITY, '$1host'))
  ) {
    return false;
  }
  try {
    const url = new URL(value);
    const isIpv6 = url.hostname.startsWith('[');
    return url.hostname === 'localhost' || isIpv6 || hasRealDomain(url.hostname);
  } catch {
    return false;
  }
}

const OID_URN = /^urn:oid:[0-2](\.(0|[1-9]\d*))+$/;
const UUID_URN = /^urn:uuid:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

export function isValidIdentifierSystem(value: string): boolean {
  return isValidFhirServerUrl(value) || OID_URN.test(value) || UUID_URN.test(value);
}

/** UI-only: the BFF accepts it. */
export function isInsecureUrl(value: string): boolean {
  return INSECURE_SCHEME.test(value);
}

/** UI-only: the BFF accepts it. */
export function isServerPageUrl(value: string): boolean {
  return SERVER_PAGE.test(value);
}
