import type {EncounterCode, EncounterTaskRow, EncounterTaskValues} from '../../../api/contracts';
import {trimmed} from '../../tasks/taskCheck';
import {SYSTEM_ID_PREFIX, TARGET_SEPARATOR} from './encounter.constants';
import type {EncounterGroup, TargetReference} from './types';

const text = (value: string | undefined): string => value?.trim() ?? '';

/** The value a row stores for a chosen reference code. */
export function encounterTypeValue(code: EncounterCode): string {
  return `${code.system}${TARGET_SEPARATOR}${code.code}`;
}

export function parseTarget(encounterType: string | undefined): TargetReference | null {
  const value = trimmed(encounterType);
  if (value === null) {
    return null;
  }
  const at = value.indexOf(TARGET_SEPARATOR);
  return at < 0 ? {system: '', code: value} : {system: value.slice(0, at), code: value.slice(at + 1)};
}

/**
 * The screen's view of the flat values: one group per local code system, in `codeSystems` order.
 * A row belongs to the group its `systemId` names; a row without one, as loaded from the BFF, to
 * the group with its address. A row nobody owns gets a group of its own. Never empty, so a new task
 * shows one group.
 */
export function groupsOf(values: EncounterTaskValues): EncounterGroup[] {
  const mappings = values.mappings ?? [];
  const taken = new Set([...(values.systemIds ?? []), ...mappings.map(row => row.systemId)]);
  let next = 0;
  const newId = (): string => {
    while (taken.has(`${SYSTEM_ID_PREFIX}${next}`)) {
      next++;
    }
    const id = `${SYSTEM_ID_PREFIX}${next}`;
    taken.add(id);
    return id;
  };

  const groups: EncounterGroup[] = (values.codeSystems ?? []).map((system, position) => ({
    id: values.systemIds?.[position] ?? newId(),
    system,
    rows: []
  }));
  mappings.forEach((row, index) => {
    let owner = groups.find(group => (row.systemId ? group.id === row.systemId : text(group.system) === text(row.system)));
    if (!owner) {
      owner = {id: row.systemId ?? newId(), system: text(row.system), rows: []};
      groups.push(owner);
    }
    owner.rows.push({row, index});
  });
  if (groups.length === 0) {
    groups.push({id: newId(), system: '', rows: []});
  }
  return groups;
}

/** Fixes each row's owner before a change, since matching by address afterwards could move it. */
function owned(values: EncounterTaskValues): {groups: EncounterGroup[]; mappings: EncounterTaskRow[]} {
  const groups = groupsOf(values);
  const mappings = [...(values.mappings ?? [])];
  groups.forEach(group =>
    group.rows.forEach(({index}) => {
      mappings[index] = {...mappings[index], systemId: group.id};
    })
  );
  return {groups, mappings};
}

function normalized(values: EncounterTaskValues, groups: EncounterGroup[], mappings: EncounterTaskRow[]): EncounterTaskValues {
  return {
    ...values,
    codeSystems: groups.map(group => group.system),
    systemIds: groups.map(group => group.id),
    mappings
  };
}

export function setSystem(values: EncounterTaskValues, position: number, system: string): EncounterTaskValues {
  const {groups, mappings} = owned(values);
  const {id} = groups[position];
  return normalized(
    values,
    groups.map((group, at) => (at === position ? {...group, system} : group)),
    mappings.map(row => (row.systemId === id ? {...row, system} : row))
  );
}

/** Changes one cell of a row, or appends the row when `index` is past the end. */
export function patchRow(
  values: EncounterTaskValues,
  position: number,
  index: number,
  patch: Partial<EncounterTaskRow>
): EncounterTaskValues {
  const {groups, mappings} = owned(values);
  if (index >= mappings.length) {
    mappings.push({system: groups[position].system, systemId: groups[position].id, ...patch});
  } else {
    mappings[index] = {...mappings[index], ...patch};
  }
  return normalized(values, groups, mappings);
}

export function addRow(values: EncounterTaskValues, position: number): EncounterTaskValues {
  const {groups, mappings} = owned(values);
  const {id, system, rows} = groups[position];
  const blank = {system, systemId: id, code: '', encounterType: ''};
  mappings.push(blank);
  if (rows.length === 0) {
    mappings.push({...blank});
  }
  return normalized(values, groups, mappings);
}

export function removeRow(values: EncounterTaskValues, index: number): EncounterTaskValues {
  const {groups, mappings} = owned(values);
  return normalized(
    values,
    groups,
    mappings.filter((_, at) => at !== index)
  );
}

export function addSystem(values: EncounterTaskValues): EncounterTaskValues {
  const {groups, mappings} = owned(values);
  const added = groupsOf({...normalized(values, groups, mappings), codeSystems: [...groups.map(group => group.system), '']});
  return normalized(values, added, mappings);
}

export function removeSystem(values: EncounterTaskValues, position: number): EncounterTaskValues {
  const {groups, mappings} = owned(values);
  const {id} = groups[position];
  return normalized(
    values,
    groups.filter((_, at) => at !== position),
    mappings.filter(row => row.systemId !== id)
  );
}

/** True when a blank system address is still waiting to be filled. */
export function hasBlankSystem(values: EncounterTaskValues): boolean {
  return groupsOf(values).some(group => text(group.system) === '');
}

/** What the saved values hold, ignoring blank rows and untouched fields, for spotting an edit. */
export function mappingsFingerprint(values: EncounterTaskValues): string {
  return JSON.stringify({
    systems: (values.codeSystems ?? []).map(text),
    rows: (values.mappings ?? []).map(row => [text(row.system), text(row.code), text(row.encounterType)])
  });
}
