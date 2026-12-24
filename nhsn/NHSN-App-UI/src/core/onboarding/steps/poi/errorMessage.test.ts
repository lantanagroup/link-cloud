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
    expect(poiErrorKey('acquisitionFrequency', REQUIRED_CODE)).toBeUndefined();
  });
});
