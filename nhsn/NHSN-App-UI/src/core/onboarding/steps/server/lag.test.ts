import {describe, expect, it} from 'vitest';
import {REQUIRED_CODE, TASK_ERROR} from '../../tasks/taskCheck';
import {changeLagPart, isZeroLag, lagDuration, lagParts, lagScreenErrors} from './lag';
import {lagPartPath} from './constants';

describe('lag', () => {
  it('splits a duration into days, hours and minutes', () => {
    expect(lagParts('P1DT2H30M')).toEqual({days: 1, hours: 2, minutes: 30});
    expect(lagParts('PT36H')).toEqual({days: 1, hours: 12, minutes: 0});
  });

  it('reads nothing, or something that is not a duration, as no lag', () => {
    expect(lagParts(undefined)).toEqual({days: 0, hours: 0, minutes: 0});
    expect(lagParts('later')).toEqual({days: 0, hours: 0, minutes: 0});
  });

  it('builds a duration that reads back the same, and leaves no lag unset', () => {
    expect(lagParts(lagDuration({days: 2, hours: 3, minutes: 5}))).toEqual({days: 2, hours: 3, minutes: 5});
    expect(lagDuration({days: 0, hours: 0, minutes: 0})).toBeUndefined();
  });

  it('puts a box in range into the duration and takes it out of the draft', () => {
    expect(changeLagPart('P1DT2H30M', {hours: ''}, 'hours', 4)).toEqual({duration: 'P1DT4H30M', draft: {}});
  });

  it('holds a cleared or out-of-range box in the draft and keeps the duration', () => {
    expect(changeLagPart('P1DT2H30M', {}, 'minutes', '')).toEqual({duration: 'P1DT2H30M', draft: {minutes: ''}});
    expect(changeLagPart('P1DT2H30M', {}, 'hours', 30)).toEqual({duration: 'P1DT2H30M', draft: {hours: 30}});
  });

  it('gives each held box its own error', () => {
    expect(lagScreenErrors({})).toEqual({});
    expect(lagScreenErrors({days: '', hours: 24})).toEqual({
      [lagPartPath('days')]: REQUIRED_CODE,
      [lagPartPath('hours')]: TASK_ERROR.outOfRange
    });
  });

  it('tells negative days apart from too many', () => {
    expect(lagScreenErrors({days: -5})).toEqual({[lagPartPath('days')]: TASK_ERROR.invalidFormat});
    expect(lagScreenErrors({days: 60})).toEqual({[lagPartPath('days')]: TASK_ERROR.outOfRange});
  });

  it('reads a lag as zero only when every box holds a value', () => {
    expect(isZeroLag(undefined, {})).toBe(true);
    expect(isZeroLag('P0DT0H0M', {})).toBe(true);
    expect(isZeroLag('PT30M', {})).toBe(false);
    expect(isZeroLag(undefined, {days: ''})).toBe(false);
  });
});
