import {describe, expect, it} from 'vitest';
import {createEmptyDraft} from '../../types';
import {isEncounterComplete} from './validate';

describe('isEncounterComplete', () => {
  it('is incomplete with no encounter data at all', () => {
    expect(isEncounterComplete(createEmptyDraft())).toBe(false);
  });

  it('is incomplete with an empty list of code systems', () => {
    const draft = createEmptyDraft();
    draft.encounter = {codeSystems: [], mappings: []};
    expect(isEncounterComplete(draft)).toBe(false);
  });

  it('is incomplete when every code system is blank', () => {
    const draft = createEmptyDraft();
    draft.encounter = {codeSystems: ['', '   '], mappings: []};
    expect(isEncounterComplete(draft)).toBe(false);
  });

  it('is complete with one code system and no mappings', () => {
    const draft = createEmptyDraft();
    draft.encounter = {codeSystems: ['http://example.invalid/encounter-type'], mappings: []};
    expect(isEncounterComplete(draft)).toBe(true);
  });

  it('is complete when only a mapping names a code system', () => {
    // What a draft can look like when its mappings come back but the list of code systems does
    // not. The step builds a group from the mapping's system, so Continue passes there too.
    const draft = createEmptyDraft();
    draft.encounter = {
      codeSystems: [],
      mappings: [{system: 'http://example.invalid/encounter-type', code: 'IP', encounterType: 'http://snomed.info/sct|32485007'}]
    };
    expect(isEncounterComplete(draft)).toBe(true);
  });

  it('stays complete while a second code system is still blank', () => {
    // The step writes the draft as the user types, so "+ Add Code System" lands a blank entry
    // before anything is typed. That alone must not relock the steps after this one; Continue
    // still refuses it.
    const draft = createEmptyDraft();
    draft.encounter = {codeSystems: ['http://example.invalid/encounter-type', ''], mappings: []};
    expect(isEncounterComplete(draft)).toBe(true);
  });

  it('stays complete while a mapping row is half filled', () => {
    const draft = createEmptyDraft();
    draft.encounter = {
      codeSystems: ['http://example.invalid/encounter-type'],
      mappings: [{system: 'http://example.invalid/encounter-type', code: 'IP', encounterType: ''}]
    };
    expect(isEncounterComplete(draft)).toBe(true);
  });
});
