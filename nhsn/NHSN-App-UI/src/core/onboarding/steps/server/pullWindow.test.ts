import {describe, expect, it} from 'vitest';
import {PULL_WINDOW} from './constants';
import {pullWindowState} from './pullWindow';

describe('pullWindowState', () => {
  it('reads no times, or blank ones, as no window', () => {
    expect(pullWindowState(undefined, undefined)).toBe(PULL_WINDOW.NONE);
    expect(pullWindowState(' ', '')).toBe(PULL_WINDOW.NONE);
  });

  it('reads two valid times in order as a window', () => {
    expect(pullWindowState('01:00', '05:30')).toBe(PULL_WINDOW.SET);
  });

  it('reads one time, a bad time or times out of order as unfinished', () => {
    expect(pullWindowState('01:00', undefined)).toBe(PULL_WINDOW.PARTIAL);
    expect(pullWindowState('25:00', '05:00')).toBe(PULL_WINDOW.PARTIAL);
    expect(pullWindowState('05:00', '01:00')).toBe(PULL_WINDOW.PARTIAL);
  });
});
