import type {HslocTaskValues} from '../../../api/contracts';
import {isValidIdentifierSystem, MAX_URL_LENGTH} from '../../tasks/rules';
import {rowField, rowKey, TASK_ERROR, TaskChecker, trimmed, type TaskCheck} from '../../tasks/taskCheck';
import {HSLOC_MAPPINGS, HSLOC_ROW_FIELD} from './constants';

export function validateHsloc(values: HslocTaskValues): TaskCheck {
  const checker = new TaskChecker();
  const rows = values.mappings ?? [];
  checker.rowCount(HSLOC_MAPPINGS, rows.length);

  rows.forEach((row, index) => {
    const path = (field: string) => rowField(HSLOC_MAPPINGS, index, field);
    checker.requireText(path(HSLOC_ROW_FIELD.CODE), row.sourceCode);
    checker.requireText(path(HSLOC_ROW_FIELD.HSLOC), row.hslocCode);
    const system = checker.requireText(path(HSLOC_ROW_FIELD.SYSTEM), row.identifierSystem, MAX_URL_LENGTH);
    if (system !== null && system.length <= MAX_URL_LENGTH && !isValidIdentifierSystem(system)) {
      checker.error(path(HSLOC_ROW_FIELD.SYSTEM), TASK_ERROR.invalidUrl);
    }
    checker.requireText(path(HSLOC_ROW_FIELD.VALUE), row.identifierValue);
  });

  if (rows.length === 0) {
    checker.missing(HSLOC_MAPPINGS);
  }

  checker.duplicates(
    rows,
    row => trimmed(row.sourceCode),
    index => rowField(HSLOC_MAPPINGS, index, HSLOC_ROW_FIELD.CODE)
  );
  checker.duplicates(
    rows,
    row => rowKey(row.identifierSystem, row.identifierValue),
    index => rowField(HSLOC_MAPPINGS, index, HSLOC_ROW_FIELD.VALUE)
  );
  return checker.result();
}
