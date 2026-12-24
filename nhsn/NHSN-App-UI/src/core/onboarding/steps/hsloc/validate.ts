import type {HslocTaskValues} from '../../../api/contracts';
import {rowField, TaskChecker, trimmed, type TaskCheck} from '../../tasks/taskCheck';
import {HSLOC_MAPPINGS, HSLOC_ROW_FIELD} from './constants';

/**
 * Mirrors HslocTaskHandler.Validate: each row needs Your (local) Code, the Location.identifier
 * system and value, and an HSLOC code; at least one row must be complete, and no local code may repeat.
 */
export function validateHsloc(values: HslocTaskValues): TaskCheck {
  const checker = new TaskChecker();
  const rows = values.mappings ?? [];
  checker.rowCount(HSLOC_MAPPINGS, rows.length);

  rows.forEach((row, index) => {
    const path = (field: string) => rowField(HSLOC_MAPPINGS, index, field);
    checker.requireText(path(HSLOC_ROW_FIELD.CODE), row.sourceCode);
    checker.requireText(path(HSLOC_ROW_FIELD.HSLOC), row.hslocCode);
    checker.requireText(path(HSLOC_ROW_FIELD.SYSTEM), row.identifierSystem);
    checker.requireText(path(HSLOC_ROW_FIELD.VALUE), row.identifierValue);
  });

  // Every row is checked above; with none, the task still needs one.
  if (rows.length === 0) {
    checker.missing(HSLOC_MAPPINGS);
  }

  checker.duplicates(
    rows,
    row => trimmed(row.sourceCode),
    index => rowField(HSLOC_MAPPINGS, index, HSLOC_ROW_FIELD.CODE)
  );
  return checker.result();
}
