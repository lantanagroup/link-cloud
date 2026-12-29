import {describe, expect, it} from 'vitest';
import {REQUIRED_CODE, TASK_ERROR} from '../../tasks/taskCheck';
import {changeFrequencyPart, frequencyBoxes, frequencyDuration, frequencyParts, frequencyScreenErrors} from './frequency';

describe('frequencyParts', () => {
  it('splits a PT#H#M frequency into hours and minutes', () => {
    expect(frequencyParts('PT1H30M')).toEqual({hours: 1, minutes: 30});
    expect(frequencyParts('PT0H90M')).toEqual({hours: 1, minutes: 30});
    expect(frequencyParts('PT24H0M')).toEqual({hours: 24, minutes: 0});
  });

  it('has no parts while the frequency is unset or in another shape', () => {
    expect(frequencyParts(undefined)).toBeUndefined();
    expect(frequencyParts('')).toBeUndefined();
    expect(frequencyParts('P1D')).toBeUndefined();
  });
});

describe('frequencyDuration', () => {
  it('writes the shape the BFF accepts', () => {
    expect(frequencyDuration({hours: 0, minutes: 5})).toBe('PT0H5M');
    expect(frequencyDuration({hours: 2, minutes: 0})).toBe('PT2H0M');
  });
});

describe('frequencyBoxes', () => {
  it('shows the saved parts, empty boxes when none is set, and a draft over either', () => {
    expect(frequencyBoxes('PT1H30M', {})).toEqual({hours: 1, minutes: 30});
    expect(frequencyBoxes(undefined, {})).toEqual({hours: '', minutes: ''});
    expect(frequencyBoxes('PT1H30M', {minutes: ''})).toEqual({hours: 1, minutes: ''});
  });
});

describe('changeFrequencyPart', () => {
  it('starts the other part at zero when nothing is set yet', () => {
    expect(changeFrequencyPart(undefined, {}, 'hours', 2)).toEqual({duration: 'PT2H0M', draft: {}});
    expect(changeFrequencyPart(undefined, {}, 'minutes', 45)).toEqual({duration: 'PT0H45M', draft: {}});
  });

  it('changes one part and keeps the other', () => {
    expect(changeFrequencyPart('PT1H30M', {}, 'hours', 3)).toEqual({duration: 'PT3H30M', draft: {}});
  });

  it('keeps a cleared box in the draft and the last good duration', () => {
    expect(changeFrequencyPart('PT1H30M', {}, 'minutes', '')).toEqual({duration: 'PT1H30M', draft: {minutes: ''}});
  });

  it('keeps an out-of-range box in the draft', () => {
    expect(changeFrequencyPart('PT1H30M', {}, 'minutes', 75)).toEqual({duration: 'PT1H30M', draft: {minutes: 75}});
    expect(changeFrequencyPart('PT1H30M', {}, 'hours', 25)).toEqual({duration: 'PT1H30M', draft: {hours: 25}});
  });

  it('clears a part from the draft once it is valid again', () => {
    expect(changeFrequencyPart('PT1H30M', {minutes: 75}, 'minutes', 15)).toEqual({duration: 'PT1H15M', draft: {}});
  });
});

describe('frequencyScreenErrors', () => {
  it('names each box left cleared or out of range', () => {
    expect(frequencyScreenErrors({hours: '', minutes: 75})).toEqual({
      'acquisitionFrequency.hours': REQUIRED_CODE,
      'acquisitionFrequency.minutes': TASK_ERROR.outOfRange
    });
  });

  it('has none for an empty draft', () => {
    expect(frequencyScreenErrors({})).toEqual({});
  });
});
