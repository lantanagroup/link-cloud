import {describe, expect, it} from 'vitest';
import {AUTOSAVE_STATUS, isUnsaved, type AutosaveStatusKind} from './constants';

describe('isUnsaved', () => {
  it.each<[AutosaveStatusKind, boolean]>([
    [AUTOSAVE_STATUS.saved, false],
    [AUTOSAVE_STATUS.pending, true],
    [AUTOSAVE_STATUS.saving, true],
    [AUTOSAVE_STATUS.invalid, true],
    [AUTOSAVE_STATUS.retrying, true],
    [AUTOSAVE_STATUS.conflict, false],
    [AUTOSAVE_STATUS.blocked, false]
  ])('%s -> %s', (kind, unsaved) => {
    expect(isUnsaved(kind)).toBe(unsaved);
  });
});
