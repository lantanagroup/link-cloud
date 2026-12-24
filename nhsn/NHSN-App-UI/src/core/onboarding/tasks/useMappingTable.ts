import {useEffect, useState, type RefObject} from 'react';
import {
  INVALID_FIELD_SELECTOR,
  MAPPING_TABLE_PAGE_SIZE,
  SHOW_ISSUE_SCROLL,
  TABLE_ROW_SELECTOR,
  TEXT_INPUT_SELECTOR
} from '../../shared/appConstants';
import type {TaskCheck} from './taskCheck';

export interface MappingTableOptions<Row> {
  rows: readonly Row[];
  tableRef: RefObject<HTMLElement>;
  pageSize?: number;
}

export function useMappingTable<Row>({rows, tableRef, pageSize = MAPPING_TABLE_PAGE_SIZE}: MappingTableOptions<Row>) {
  const [requestedPage, setPage] = useState(1);
  const [revealing, setRevealing] = useState<number | null>(null);

  const pageCount = Math.max(1, Math.ceil(rows.length / pageSize));
  const page = Math.min(requestedPage, pageCount);
  const first = (page - 1) * pageSize;
  const pageIndices = rows.slice(first, first + pageSize).map((_, offset) => first + offset);

  useEffect(() => {
    if (revealing === null || revealing >= rows.length) {
      return;
    }
    const target = Math.floor(revealing / pageSize) + 1;
    if (target !== page) {
      setPage(target);
      return;
    }
    const row = tableRef.current?.querySelectorAll(TABLE_ROW_SELECTOR)[pageIndices.indexOf(revealing)];
    const invalid = row?.querySelector<HTMLElement>(INVALID_FIELD_SELECTOR);
    const field =
      (invalid?.querySelector<HTMLElement>(TEXT_INPUT_SELECTOR) ?? invalid) || row?.querySelector<HTMLElement>(TEXT_INPUT_SELECTOR);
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

export function firstIssueRow(list: string, check: TaskCheck): number | undefined {
  const paths = [...Object.keys(check.errors), ...check.missing];
  const rowPrefix = `${list}[`;
  const indices = paths.filter(path => path.startsWith(rowPrefix)).map(path => Number.parseInt(path.slice(rowPrefix.length), 10));
  if (indices.length > 0) {
    return Math.min(...indices);
  }
  return paths.length > 0 ? 0 : undefined;
}
