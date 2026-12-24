import type {EncounterCode, EncounterTaskRow, EncounterTaskValues} from '../../../api/contracts';
import {trimmed} from '../../tasks/taskCheck';
import {TARGET_SEPARATOR} from './encounter.constants';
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
 * The screen's view of the flat values: one group per local code system, in `codeSystems` order,
 * with the rows whose `system` equals it. A row under an unlisted system gets a group of its own,
 * and a blank row belongs to the first blank group. Never empty, so a new task shows one group.
 */
export function groupsOf(values: EncounterTaskValues): EncounterGroup[] {
  const mappings = values.mappings ?? [];
  const systems = [...(values.codeSystems ?? [])];
  mappings.forEach(row => {
    const system = text(row.system);
    if (!systems.some(known => text(known) === system)) {
      systems.push(system);
    }
  });
  if (systems.length === 0) {
    systems.push('');
  }
  const groups: EncounterGroup[] = systems.map(system => ({
    system,
    rows: []
  }));
  mappings.forEach((row, index) => {
    const owner = groups.find(group => text(group.system) === text(row.system));
    owner?.rows.push({row, index});
  });
  return groups;
}

function normalized(values: EncounterTaskValues, groups: EncounterGroup[], mappings = values.mappings ?? []): EncounterTaskValues {
  return {
    ...values,
    codeSystems: groups.map(group => group.system),
    mappings
  };
}

export function setSystem(values: EncounterTaskValues, position: number, system: string): EncounterTaskValues {
  const groups = groupsOf(values);
  const owned = new Set(groups[position].rows.map(({index}) => index));
  const mappings = (values.mappings ?? []).map((row, index) => (owned.has(index) ? {...row, system} : row));
  return normalized(
    values,
    groups.map((group, at) => (at === position ? {...group, system} : group)),
    mappings
  );
}

/** Changes one cell of a row, or appends the row when `index` is past the end. */
export function patchRow(
  values: EncounterTaskValues,
  position: number,
  index: number,
  patch: Partial<EncounterTaskRow>
): EncounterTaskValues {
  const groups = groupsOf(values);
  const mappings = [...(values.mappings ?? [])];
  if (index >= mappings.length) {
    mappings.push({system: groups[position].system, ...patch});
  } else {
    mappings[index] = {...mappings[index], ...patch};
  }
  return normalized(values, groups, mappings);
}

export function addRow(values: EncounterTaskValues, position: number): EncounterTaskValues {
  const groups = groupsOf(values);
  const mappings = [...(values.mappings ?? [])];
  const needsBlank = groups[position].rows.length === 0;
  mappings.push({
    system: groups[position].system,
    code: '',
    encounterType: ''
  });
  if (needsBlank) {
    mappings.push({
      system: groups[position].system,
      code: '',
      encounterType: ''
    });
  }
  return normalized(values, groups, mappings);
}

export function removeRow(values: EncounterTaskValues, index: number): EncounterTaskValues {
  const groups = groupsOf(values);
  return normalized(
    values,
    groups,
    (values.mappings ?? []).filter((_, at) => at !== index)
  );
}

export function addSystem(values: EncounterTaskValues): EncounterTaskValues {
  const groups = groupsOf(values);
  return normalized(values, [...groups, {system: '', rows: []}]);
}

export function removeSystem(values: EncounterTaskValues, position: number): EncounterTaskValues {
  const groups = groupsOf(values);
  const dropped = new Set(groups[position].rows.map(({index}) => index));
  const mappings = (values.mappings ?? []).filter((_, index) => !dropped.has(index));
  return normalized(
    values,
    groups.filter((_, at) => at !== position),
    mappings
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
