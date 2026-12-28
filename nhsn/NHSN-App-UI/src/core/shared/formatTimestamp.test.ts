import {describe, expect, it} from 'vitest';
import {formatTimestamp} from './formatTimestamp';

describe('formatTimestamp', () => {
  const local = new Date(2026, 11, 11, 9, 44).toISOString();

  it('puts the day before the month for any English locale, with a 24-hour clock', () => {
    expect(formatTimestamp(local, 'en-US')).toBe('11 Dec, 09:44');
    expect(formatTimestamp(local, 'en')).toBe('11 Dec, 09:44');
  });

  it('uses the locale itself for other languages', () => {
    expect(formatTimestamp(local, 'de')).toContain('09:44');
  });
});
