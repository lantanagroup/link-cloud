import {describe, expect, it} from 'vitest';
import type {CensusListKey, PoiTaskValues} from '../../../api/contracts';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {MAX_TASK_TEXT_LENGTH} from '../../tasks/rules';
import {TASK_ERROR, isCheckComplete} from '../../tasks/taskCheck';
import {listIdPath, POI_FIELD} from './constants';
import {validatePoi} from './validate';

const COMPLETE: PoiTaskValues = {
  patientListIds: {
    'admit-lt-24': 'list-1',
    'admit-24-to-48': 'list-2',
    'admit-gt-48': 'list-3',
    'discharge-lt-24': 'list-4',
    'discharge-24-to-48': 'list-5',
    'discharge-gt-48': 'list-6'
  },
  acquisitionFrequency: 'PT2H0M'
};

function withId(key: CensusListKey, id: string): PoiTaskValues {
  return {...COMPLETE, patientListIds: {...COMPLETE.patientListIds, [key]: id}};
}

describe('CENSUS_LIST_KEYS', () => {
  it('holds the six slots in the order the BFF uses', () => {
    expect(CENSUS_LIST_KEYS).toEqual([
      'admit-lt-24',
      'admit-24-to-48',
      'admit-gt-48',
      'discharge-lt-24',
      'discharge-24-to-48',
      'discharge-gt-48'
    ]);
  });
});

describe('validatePoi', () => {
  it('accepts six distinct ids and a frequency', () => {
    expect(isCheckComplete(validatePoi(COMPLETE))).toBe(true);
  });

  it('marks an empty task missing, in slot order, with no errors', () => {
    const check = validatePoi({});

    expect(check.errors).toEqual({});
    expect(check.missing).toEqual([...CENSUS_LIST_KEYS.map(listIdPath), POI_FIELD.FREQUENCY]);
  });

  it('treats a blank id as unfinished, not as an error', () => {
    const check = validatePoi(withId('admit-gt-48', '   '));

    expect(check.errors).toEqual({});
    expect(check.missing).toEqual([listIdPath('admit-gt-48')]);
  });

  it('trims an id before checking it', () => {
    expect(isCheckComplete(validatePoi(withId('admit-gt-48', '  list-3  ')))).toBe(true);
  });

  it.each(['has space', 'under_score', 'slash/id'])('refuses %j as an id', id => {
    expect(validatePoi(withId('admit-gt-48', id)).errors).toEqual({[listIdPath('admit-gt-48')]: TASK_ERROR.invalidFhirId});
  });

  it('accepts an id of exactly 64 characters', () => {
    expect(isCheckComplete(validatePoi(withId('admit-gt-48', 'a'.repeat(64))))).toBe(true);
  });

  it.each([65, MAX_TASK_TEXT_LENGTH + 1])('says a %i character id is too long', length => {
    expect(validatePoi(withId('admit-gt-48', 'a'.repeat(length))).errors).toEqual({
      [listIdPath('admit-gt-48')]: TASK_ERROR.tooLong
    });
  });

  it('flags the later slot of a repeated id, ignoring case and spaces, and leaves the first clean', () => {
    const check = validatePoi({
      ...COMPLETE,
      patientListIds: {...COMPLETE.patientListIds, 'admit-24-to-48': 'LIST-1', 'discharge-lt-24': ' list-1 '}
    });

    expect(check.errors).toEqual({
      [listIdPath('admit-24-to-48')]: TASK_ERROR.duplicateRow,
      [listIdPath('discharge-lt-24')]: TASK_ERROR.duplicateRow
    });
  });

  it('does not call two blank ids duplicates', () => {
    expect(validatePoi({acquisitionFrequency: 'PT2H0M'}).errors).toEqual({});
  });

  it('requires a frequency but treats an empty one as unfinished', () => {
    const check = validatePoi({...COMPLETE, acquisitionFrequency: ' '});

    expect(check.errors).toEqual({});
    expect(check.missing).toEqual([POI_FIELD.FREQUENCY]);
  });

  it.each(['soon', 'PT2H', 'P1D', '2 hours'])('refuses %j as a frequency', frequency => {
    expect(validatePoi({...COMPLETE, acquisitionFrequency: frequency}).errors).toEqual({
      [POI_FIELD.FREQUENCY]: TASK_ERROR.invalidDuration
    });
  });

  it.each(['PT0H4M', 'PT24H1M', 'PT25H0M'])('refuses %j as outside 5 to 1440 minutes', frequency => {
    expect(validatePoi({...COMPLETE, acquisitionFrequency: frequency}).errors).toEqual({
      [POI_FIELD.FREQUENCY]: TASK_ERROR.outOfRange
    });
  });

  it.each(['PT0H5M', 'PT1H30M', 'PT24H0M', ' PT2H0M '])('accepts %j as a frequency', frequency => {
    expect(isCheckComplete(validatePoi({...COMPLETE, acquisitionFrequency: frequency}))).toBe(true);
  });
});
