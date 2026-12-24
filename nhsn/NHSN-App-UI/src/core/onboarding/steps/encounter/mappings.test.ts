import {describe, expect, it} from 'vitest';
import type {EncounterTaskValues} from '../../../api/contracts';
import {
  addRow,
  addSystem,
  encounterTypeValue,
  groupsOf,
  hasBlankSystem,
  mappingsFingerprint,
  parseTarget,
  patchRow,
  removeRow,
  removeSystem,
  setSystem
} from './mappings';

const A = 'https://a.org/types';
const B = 'https://b.org/types';

const VALUES: EncounterTaskValues = {
  codeSystems: [A, B],
  mappings: [
    {system: A, code: '1', encounterType: 'x|1'},
    {system: B, code: '2', encounterType: 'x|2'},
    {system: A, code: '3', encounterType: 'x|3'}
  ]
};

describe('encounter mappings', () => {
  it('starts with one blank group', () => {
    expect(groupsOf({})).toEqual([{system: '', rows: []}]);
  });

  it('groups rows by their system, keeping the flat index', () => {
    const [a, b] = groupsOf(VALUES);

    expect(a.rows.map(({index}) => index)).toEqual([0, 2]);
    expect(b.rows.map(({index}) => index)).toEqual([1]);
  });

  it('gives a row under an unlisted system a group of its own', () => {
    const groups = groupsOf({
      codeSystems: [A],
      mappings: [{system: B, code: '9'}]
    });

    expect(groups.map(group => group.system)).toEqual([A, B]);
  });

  it("changes a system in codeSystems and in that group's rows together", () => {
    const next = setSystem(VALUES, 0, 'https://c.org/t');

    expect(next.codeSystems).toEqual(['https://c.org/t', B]);
    expect(next.mappings?.map(row => row.system)).toEqual(['https://c.org/t', B, 'https://c.org/t']);
  });

  it('appends a row for a blank group when its first cell is edited', () => {
    const next = patchRow({}, 0, 0, {code: 'IP'});

    expect(next).toEqual({
      codeSystems: [''],
      mappings: [{system: '', code: 'IP'}]
    });
  });

  it("adds a mapping with the group's system, and two when the group only showed its blank row", () => {
    expect(addRow(VALUES, 1).mappings).toHaveLength(4);
    expect(addRow({codeSystems: [A]}, 0).mappings).toHaveLength(2);
  });

  it('removes a row by index', () => {
    expect(removeRow(VALUES, 1).mappings?.map(row => row.code)).toEqual(['1', '3']);
  });

  it('adds a blank system and removes a system with its rows', () => {
    expect(addSystem(VALUES).codeSystems).toEqual([A, B, '']);
    expect(hasBlankSystem(addSystem(VALUES))).toBe(true);
    const next = removeSystem(VALUES, 0);

    expect(next.codeSystems).toEqual([B]);
    expect(next.mappings?.map(row => row.code)).toEqual(['2']);
  });

  it('writes and reads a reference code', () => {
    const value = encounterTypeValue({
      system: 'http://www.ama-assn.org/go/cpt',
      code: '99221',
      display: 'x'
    });

    expect(value).toBe('http://www.ama-assn.org/go/cpt|99221');
    expect(parseTarget(value)).toEqual({
      system: 'http://www.ama-assn.org/go/cpt',
      code: '99221'
    });
    expect(parseTarget('  ')).toBeNull();
  });

  it('fingerprints what matters for spotting an edit', () => {
    expect(mappingsFingerprint(VALUES)).toBe(
      mappingsFingerprint({
        ...VALUES,
        mappings: VALUES.mappings!.map(row => ({...row, display: 'new'}))
      })
    );
    expect(mappingsFingerprint(VALUES)).not.toBe(mappingsFingerprint(removeRow(VALUES, 0)));
  });
});
