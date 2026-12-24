import {useEffect, useState, type RefObject} from 'react';
import {INVALID_FIELD_SELECTOR, MAPPING_TABLE_PAGE_SIZE, SHOW_ISSUE_SCROLL} from '../../shared/appConstants';
import type {TaskCheck} from './taskCheck';

export interface MappingTableOptions<Row> {
  rows: readonly Row[];
  /** Holds the table, so a revealed row's field can be focused. */
  tableRef: RefObject<HTMLElement>;
  pageSize?: number;
}

/**
 * Paging for an editable mapping table (HSLOC, Encounter). Rows keep the order the user entered
 * them; `pageIndices` are the row indices on the current page. Removing the last row of a page
 * shows the page before it. `revealRow` shows a row's page and focuses its first invalid field, or
 * its first field; call it for a row just added too, it waits for the row to render. Give `page`,
 * `pageSize`, `totalCount` and `setPage` to the DataTable's `paging`: it hides the pager when every
 * row fits on one page.
 */
export function useMappingTable<Row>({rows, tableRef, pageSize = MAPPING_TABLE_PAGE_SIZE}: MappingTableOptions<Row>) {
  const [requestedPage, setPage] = useState(1);
  const [revealing, setRevealing] = useState<number | null>(null);

  const pageCount = Math.max(1, Math.ceil(rows.length / pageSize));
  const page = Math.min(requestedPage, pageCount);
  const first = (page - 1) * pageSize;
  const pageIndices = rows.slice(first, first + pageSize).map((_, offset) => first + offset);

  // Each step of a reveal may need a render first: the new row, then its page.
  useEffect(() => {
    if (revealing === null || revealing >= rows.length) {
      return;
    }
    const target = Math.floor(revealing / pageSize) + 1;
    if (target !== page) {
      setPage(target);
      return;
    }
    const row = tableRef.current?.querySelectorAll('tbody tr')[pageIndices.indexOf(revealing)];
    const invalid = row?.querySelector<HTMLElement>(INVALID_FIELD_SELECTOR);
    const field = (invalid?.querySelector<HTMLElement>('input, textarea') ?? invalid) || row?.querySelector<HTMLElement>('input, textarea');
    field?.focus();
    field?.scrollIntoView?.(SHOW_ISSUE_SCROLL);
    setRevealing(null);
  });

  return {
    page,
    pageSize,
    totalCount: rows.length,
    setPage,
    pageIndices,
    revealRow: setRevealing
  };
}

/**
 * The lowest row index of `list` with an error or a missing value in `check`, for Next to reveal;
 * 0 when only the list itself is missing; undefined when nothing is wrong.
 */
export function firstIssueRow(list: string, check: TaskCheck): number | undefined {
  const paths = [...Object.keys(check.errors), ...check.missing];
  const rowPrefix = `${list}[`;
  const indices = paths.filter(path => path.startsWith(rowPrefix)).map(path => Number.parseInt(path.slice(rowPrefix.length), 10));
  if (indices.length > 0) {
    return Math.min(...indices);
  }
  return paths.length > 0 ? 0 : undefined;
}
