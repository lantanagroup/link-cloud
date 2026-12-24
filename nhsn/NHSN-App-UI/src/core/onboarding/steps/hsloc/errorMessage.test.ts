import {describe, expect, it} from 'vitest';
import {REQUIRED_CODE, TASK_ERROR} from '../../tasks/taskCheck';
import {hslocErrorKey} from './errorMessage';

describe('hslocErrorKey', () => {
  it('words a row error for the cell it sits under', () => {
    expect(hslocErrorKey('mappings[3].sourceCode', REQUIRED_CODE)).toBe('mapLocationCodes.errors.codeRequired');
    expect(hslocErrorKey('mappings[0].sourceCode', TASK_ERROR.duplicateRow)).toBe('mapLocationCodes.errors.codeDuplicate');
    expect(hslocErrorKey('mappings[1].hslocCode', REQUIRED_CODE)).toBe('mapLocationCodes.errors.hslocRequired');
  });

  it('leaves other errors to the shared text', () => {
    expect(hslocErrorKey('mappings[1].identifierSystem', TASK_ERROR.tooLong)).toBeUndefined();
  });

  it('says a mapping is needed when there are none', () => {
    expect(hslocErrorKey('mappings', REQUIRED_CODE)).toBe('mapLocationCodes.errors.mappingsRequired');
  });
});
