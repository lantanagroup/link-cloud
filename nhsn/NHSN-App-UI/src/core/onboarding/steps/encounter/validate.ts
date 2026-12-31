import type {EncounterTaskValues} from '../../../api/contracts';
import {isSecureSystemUrl, MAX_URL_LENGTH} from '../../tasks/rules';
import {rowKey, TASK_ERROR, TaskChecker, trimmed, type TaskCheck} from '../../tasks/taskCheck';
import {cellPath, ENCOUNTER_FIELD, FIRST_GROUP, systemPath} from './encounter.constants';
import {groupsOf} from './mappings';

/** Mirrors EncounterTaskHandler.Validate, plus UI-only checks that each code system is an https:// address used once. */
export function validateEncounter(values: EncounterTaskValues): TaskCheck {
  const checker = new TaskChecker();
  const systems = values.codeSystems ?? [];
  const mappings = values.mappings ?? [];

  systems.forEach((system, index) => checker.optionalText(systemPath(index), system));
  checker.rowCount(ENCOUNTER_FIELD.SYSTEMS, systems.length);
  checker.rowCount(ENCOUNTER_FIELD.MAPPINGS, mappings.length);

  const groups = groupsOf(values);
  groups.forEach((group, position) => {
    const address = trimmed(group.system);
    if (address === null) {
      if (position === FIRST_GROUP || group.rows.some(({row}) => trimmed(row.code) !== null || trimmed(row.encounterType) !== null)) {
        checker.missing(systemPath(position));
      }
    } else if (address.length <= MAX_URL_LENGTH && !isSecureSystemUrl(address)) {
      checker.error(systemPath(position), TASK_ERROR.invalidUrl);
    }
  });

  checker.duplicates(
    groups,
    group => trimmed(group.system),
    position => systemPath(position)
  );

  const owners = new Map(groups.flatMap(group => group.rows.map(({index}) => [index, group.id] as const)));
  let complete = 0;
  mappings.forEach((row, index) => {
    const system = checker.optionalText(cellPath(index, ENCOUNTER_FIELD.SYSTEM), row.system);
    const code = checker.optionalText(cellPath(index, ENCOUNTER_FIELD.CODE), row.code);
    checker.optionalText(cellPath(index, ENCOUNTER_FIELD.DISPLAY), row.display);
    const target = checker.optionalText(cellPath(index, ENCOUNTER_FIELD.TARGET), row.encounterType);
    const blank = [
      [system, ENCOUNTER_FIELD.SYSTEM],
      [code, ENCOUNTER_FIELD.CODE],
      [target, ENCOUNTER_FIELD.TARGET]
    ].filter(([value]) => value === null);
    blank.forEach(([, field]) => checker.missing(cellPath(index, field as string)));
    if (blank.length === 0) {
      complete++;
    }
  });
  if (complete === 0) {
    checker.missing(ENCOUNTER_FIELD.MAPPINGS);
  }

  checker.duplicates(
    mappings.map((row, index) => (trimmed(row.system) === null ? null : rowKey(owners.get(index), row.code))),
    key => key,
    index => cellPath(index, ENCOUNTER_FIELD.CODE)
  );
  return checker.result();
}
