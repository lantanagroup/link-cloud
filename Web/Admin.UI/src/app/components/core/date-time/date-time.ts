// How the app shows a moment a service sent (UTC, ISO 8601, e.g. 2026-12-18T23:34:22Z): in the viewer's own time
// zone, with the zone named so two people comparing screens can tell why their times differ, and the exact UTC
// time on hover. One place, so every screen that uses it reads the same. Built on the browser's Intl API; no library.
//   dateTime   18 Dec 2026, 6:34 PM EST     (IST in India; GMT+4 where the zone has no common name)
//   date       18 Dec 2026
//   utc        18 Dec 2026, 23:34:22 UTC    (the hover text)

/** How much of a moment to show. */
export type DateTimeStyle = 'dateTime' | 'date';

// en-US gives the short zone names people know (EST, PDT); built once each, as formatters are costly to create.
const formatters = new Map<string, Intl.DateTimeFormat>();

function formatter(key: string, options: Intl.DateTimeFormatOptions): Intl.DateTimeFormat {
  let found = formatters.get(key);
  if (!found) {
    found = new Intl.DateTimeFormat('en-US', options);
    formatters.set(key, found);
  }
  return found;
}

function parts(date: Date, key: string, options: Intl.DateTimeFormatOptions): Record<string, string> {
  return Object.fromEntries(formatter(key, options).formatToParts(date).map(part => [part.type, part.value]));
}

function toDate(iso: string | null | undefined): Date | null {
  if (!iso) {
    return null;
  }
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? null : date;
}

/**
 * The moment as the viewer reads it, or '' when there is none or it cannot be read.
 * `timeZone` is for tests; the screens always use the viewer's own.
 */
export function formatDateTime(iso: string | null | undefined, style: DateTimeStyle = 'dateTime', timeZone?: string): string {
  const date = toDate(iso);
  if (!date) {
    return '';
  }
  const zone = timeZone ? { timeZone } : {};
  const day = parts(date, `date|${timeZone ?? ''}`, { day: 'numeric', month: 'short', year: 'numeric', ...zone });
  const dateText = `${day['day']} ${day['month']} ${day['year']}`;
  if (style === 'date') {
    return dateText;
  }
  const time = parts(date, `time|${timeZone ?? ''}`, { hour: 'numeric', minute: '2-digit', hour12: true, timeZoneName: 'short', ...zone });
  const zoneName = ZONE_NAMES[timeZone ?? viewerZone()] ?? time['timeZoneName'];
  return `${dateText}, ${time['hour']}:${time['minute']} ${time['dayPeriod']} ${zoneName}`;
}

/**
 * Names people use for zones the browser's en-US names only give as an offset (India would read GMT+5:30).
 * The US zones need no entry: en-US already names them (EST, CDT, PST...).
 */
const ZONE_NAMES: Record<string, string> = {
  'Asia/Kolkata': 'IST',
  'Asia/Calcutta': 'IST'
};

function viewerZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone;
}

/** The exact moment in UTC, to the second: the hover text. */
export function formatUtc(iso: string | null | undefined): string {
  const date = toDate(iso);
  if (!date) {
    return '';
  }
  const utc = parts(date, 'utc', {
    day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23', timeZone: 'UTC'
  });
  return `${utc['day']} ${utc['month']} ${utc['year']}, ${utc['hour']}:${utc['minute']}:${utc['second']} UTC`;
}
