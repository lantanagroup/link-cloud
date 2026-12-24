const TIMESTAMP_FORMAT: Intl.DateTimeFormatOptions = {
  day: 'numeric',
  month: 'short',
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23'
};

/** `en-US` would put the month first. */
const ENGLISH_LOCALE = 'en-GB';

export function formatTimestamp(iso: string, language: string): string {
  const locale = language.startsWith('en') ? ENGLISH_LOCALE : language;
  return new Intl.DateTimeFormat(locale, TIMESTAMP_FORMAT).format(new Date(iso));
}
