import {useMemo, useRef, useState} from 'react';
import {useTranslation} from 'react-i18next';
import type {HslocTaskRow} from '../../../api/contracts';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {rowField, TASK_ERROR} from '../../tasks/taskCheck';
import {HSLOC_CELL_KEY_SEPARATOR, HSLOC_MAPPINGS, HSLOC_ROW_FIELD, HSLOC_ROW_ID_PREFIX} from './constants';
import {hslocErrorKey} from './errorMessage';
import {isBlankRow} from './mappings';
import type {HslocForm, HslocRowField, HslocRows} from './types';

const ROW_FIELDS: readonly HslocRowField[] = Object.values(HSLOC_ROW_FIELD);

export function useHslocRows(form: HslocForm, onRowAdded: (index: number) => void): HslocRows {
  const {t} = useTranslation(['onboarding', 'common']);
  const {notifySuccess} = useNotifications();
  const mappings = useMemo(() => form.values.mappings ?? [], [form.values.mappings]);
  const nextRowId = useRef(0);
  const newRowId = () => `${HSLOC_ROW_ID_PREFIX}${nextRowId.current++}`;
  const [rowIds, setRowIds] = useState<string[]>(() => mappings.map(newRowId));
  const [visited, setVisited] = useState<ReadonlySet<string>>(() => new Set());
  const [revealed, setRevealed] = useState<ReadonlySet<string>>(() => new Set());

  if (rowIds.length !== mappings.length) {
    setRowIds(mappings.map(newRowId));
  }

  const rowKey = (index: number) => rowIds[index] ?? `${HSLOC_ROW_ID_PREFIX}${index}`;
  const cellKey = (index: number, field: HslocRowField) => `${rowKey(index)}${HSLOC_CELL_KEY_SEPARATOR}${field}`;

  const update = (path: string, change: (rows: HslocTaskRow[]) => HslocTaskRow[]) =>
    form.update(path, current => ({...current, mappings: change(current.mappings ?? [])}));

  const replaceAll = (rows: HslocTaskRow[]) => {
    update(HSLOC_MAPPINGS, () => rows);
    setRowIds(rows.map(newRowId));
  };

  const removeRow = (index: number) => {
    const before = form.values.mappings ?? [];
    const idsBefore = rowIds;
    update(HSLOC_MAPPINGS, rows => rows.filter((_, at) => at !== index));
    setRowIds(ids => ids.filter((_, at) => at !== index));
    notifySuccess(t('common:mappingTable.removed'), {
      label: t('common:mappingTable.undo'),
      onAction: () => {
        update(HSLOC_MAPPINGS, () => before);
        setRowIds(idsBefore);
      }
    });
  };

  return {
    mappings,
    rowKey,
    rowError: (index, field) => {
      const key = cellKey(index, field);
      const path = rowField(HSLOC_MAPPINGS, index, field);
      // A duplicate needs filled values, so it shows while typing rather than waiting for the field to be left.
      if (form.check.errors[path] === TASK_ERROR.duplicateRow) {
        return t(hslocErrorKey(path, TASK_ERROR.duplicateRow) ?? '');
      }
      const shown = revealed.has(key) || (visited.has(key) && !isBlankRow(mappings[index]));
      return shown ? form.error(path) : undefined;
    },
    leaveCell: (index, field) => {
      const key = cellKey(index, field);
      setVisited(current => (current.has(key) ? current : new Set([...current, key])));
      form.touch(rowField(HSLOC_MAPPINGS, index, field));
    },
    setCell: (index, field, value) =>
      update(`${HSLOC_MAPPINGS}[${index}]`, rows => rows.map((row, at) => (at === index ? {...row, [field]: value} : row))),
    revealAll: () =>
      setRevealed(current => new Set([...current, ...mappings.flatMap((_, index) => ROW_FIELDS.map(field => cellKey(index, field)))])),
    addRow: () => {
      update(HSLOC_MAPPINGS, rows => [...rows, {}]);
      setRowIds(ids => [...ids, newRowId()]);
      onRowAdded(mappings.length);
    },
    removeRow,
    replaceAll
  };
}
