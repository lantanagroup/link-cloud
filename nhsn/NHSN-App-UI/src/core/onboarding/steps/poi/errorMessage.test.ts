import {describe, expect, it} from 'vitest';
import {REQUIRED_CODE, TASK_ERROR} from '../../tasks/taskCheck';
import {poiErrorKey} from './errorMessage';

describe('poiErrorKey', () => {
  it.each([
    [REQUIRED_CODE, 'poi.errors.idRequired'],
    [TASK_ERROR.invalidFhirId, 'poi.errors.idInvalid'],
    [TASK_ERROR.tooLong, 'poi.errors.idTooLong'],
    [TASK_ERROR.duplicateRow, 'poi.errors.idDuplicate']
  ])('words %s for any list id', (code, key) => {
    expect(poiErrorKey('patientListIds.admit-lt-24', code)).toBe(key);
    expect(poiErrorKey('patientListIds.discharge-gt-48', code)).toBe(key);
  });

  it('leaves other codes and other fields to the generic copy', () => {
    expect(poiErrorKey('patientListIds.admit-lt-24', TASK_ERROR.outOfRange)).toBeUndefined();
    expect(poiErrorKey('acquisitionFrequency', TASK_ERROR.tooLong)).toBeUndefined();
  });

  it.each([
    ['acquisitionFrequency', REQUIRED_CODE, 'poi.errors.frequencyRequired'],
    ['acquisitionFrequency', TASK_ERROR.invalidDuration, 'poi.errors.frequencyInvalid'],
    ['acquisitionFrequency', TASK_ERROR.outOfRange, 'poi.errors.frequencyRange'],
    ['acquisitionFrequency.hours', REQUIRED_CODE, 'poi.errors.hoursRequired'],
    ['acquisitionFrequency.hours', TASK_ERROR.outOfRange, 'poi.errors.hoursRange'],
    ['acquisitionFrequency.minutes', REQUIRED_CODE, 'poi.errors.minutesRequired'],
    ['acquisitionFrequency.minutes', TASK_ERROR.outOfRange, 'poi.errors.minutesRange']
  ])('words %s %s for the frequency', (path, code, key) => {
    expect(poiErrorKey(path, code)).toBe(key);
  });
});
