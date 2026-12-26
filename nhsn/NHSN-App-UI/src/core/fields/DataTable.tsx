import {createContext, useContext, useMemo} from 'react';
import type {ReactNode} from 'react';
import {Grid, GridColumn, GridNoRecords} from '@progress/kendo-react-grid';
import type {GridCustomCellProps, GridCustomHeaderCellProps, GridCustomRowProps} from '@progress/kendo-react-grid';
import {Button} from './Button';
import './DataTable.css';
import {
  BUTTON_KIND,
  DATA_TABLE_INVALID_KEY,
  DATA_TABLE_ROW_KEY,
  ICON_NAME,
  PAGER_ICON_SIZE,
  PAGER_SPAN
} from '../shared/appConstants';

const SORT_ASCENDING_MARK = '↑';
const SORT_DESCENDING_MARK = '↓';

export interface PagerLabels {
  /** Names the pager's navigation, for example "Patient list pages". */
  ariaLabel: string;
  /** Builds "Showing 1–10 of 48". */
  range: (from: number, to: number, total: number) => string;
  /** Builds a page button's name, for example "Page 3". */
  page: (page: number) => string;
  previous: string;
  next: string;
}

export interface PagerProps {
  /** 1-based. */
  page: number;
  pageSize: number;
  totalCount: number;
  onPageChange: (page: number) => void;
  labels: PagerLabels;
}

/** The pages either side of the current one, within the page count. */
export function visiblePages(page: number, pageCount: number): number[] {
  const first = Math.max(1, Math.min(page - PAGER_SPAN, pageCount - 2 * PAGER_SPAN));
  const last = Math.min(pageCount, first + 2 * PAGER_SPAN);
  return Array.from({length: last - first + 1}, (_, index) => first + index);
}

/** The design's light pager: the count on the left, numbered pages on the right. */
export function Pager({page, pageSize, totalCount, onPageChange, labels}: PagerProps) {
  const pageCount = Math.max(1, Math.ceil(totalCount / pageSize));
  const from = totalCount === 0 ? 0 : (page - 1) * pageSize + 1;
  const to = Math.min(totalCount, page * pageSize);

  return (
    <nav className="nhsn-link__ds-pager" aria-label={labels.ariaLabel}>
      <span className="nhsn-link__ds-pager-info">{labels.range(from, to, totalCount)}</span>
      <span className="nhsn-link__ds-pager-pages">
        <Button
          kind={BUTTON_KIND.ICON}
          icon={ICON_NAME.ARROW_LEFT}
          iconSize={PAGER_ICON_SIZE}
          label={labels.previous}
          disabled={page <= 1}
          onClick={() => onPageChange(page - 1)}
        />
        {visiblePages(page, pageCount).map(item => (
          <button
            key={item}
            type="button"
            className={item === page ? 'nhsn-link__ds-pager-button nhsn-link__ds-pager-button--current' : 'nhsn-link__ds-pager-button'}
            aria-label={labels.page(item)}
            aria-current={item === page ? 'page' : undefined}
            onClick={() => onPageChange(item)}>
            {item}
          </button>
        ))}
        <Button
          kind={BUTTON_KIND.ICON}
          icon={ICON_NAME.ARROW_RIGHT}
          iconSize={PAGER_ICON_SIZE}
          label={labels.next}
          disabled={page >= pageCount}
          onClick={() => onPageChange(page + 1)}
        />
      </span>
    </nav>
  );
}

export interface DataTableColumn {
  /** The row field the column shows. */
  key: string;
  /** Already translated. */
  label: string;
  /** For example `"120px"` or `"25%"`; columns without one share the rest. */
  width?: string;
  /** The header becomes a button that asks the caller to sort by this column. */
  sortable?: boolean;
}

/** Cells may hold text or a control, such as a hidden-label TextField in an editable grid. */
export type DataTableRow = Record<string, ReactNode>;

export interface DataTablePaging {
  /** 1-based. */
  page: number;
  pageSize: number;
  /** All rows across pages; `rows` holds only the current page. */
  totalCount: number;
  onPageChange: (page: number) => void;
  labels: PagerLabels;
}

export interface DataTableSort {
  /** The `key` of the sorted column. */
  key: string;
  descending: boolean;
}

export interface DataTableProps {
  columns: DataTableColumn[];
  rows: DataTableRow[];
  /** A stable key from the row's data, not its position. */
  getRowKey: (row: DataTableRow) => string;
  /** Marks a row of an editable grid that has an error. */
  isRowInvalid?: (row: DataTableRow) => boolean;
  /** Already translated, shown when `rows` is empty. */
  emptyLabel: string;
  paging?: DataTablePaging;
  /** The sort the caller applied. The table does not reorder its rows; the caller sorts, usually on the server. */
  sort?: DataTableSort;
  onSortChange?: (sort: DataTableSort) => void;
}

function MarkedRow({trProps, dataItem, children}: GridCustomRowProps) {
  const invalid = Boolean(dataItem[DATA_TABLE_INVALID_KEY]);
  return (
    <tr {...trProps} className={invalid ? `${trProps?.className ?? ''} nhsn-link__ds-table-row--invalid` : trProps?.className}>
      {children}
    </tr>
  );
}

function NodeCell({tdProps, dataItem, field}: GridCustomCellProps) {
  return <td {...tdProps}>{field ? (dataItem[field] as ReactNode) : null}</td>;
}

interface SortState {
  sort?: DataTableSort;
  onSortChange?: (sort: DataTableSort) => void;
}

const SortContext = createContext<SortState>({});

function SortHeaderCell({thProps, title, field}: GridCustomHeaderCellProps) {
  const {sort, onSortChange} = useContext(SortContext);
  const key = field ?? '';
  const active = sort?.key === key;
  const ariaSort = active ? (sort.descending ? 'descending' : 'ascending') : 'none';
  const {
    ariaSort: _kendoSort,
    ariaLabel,
    ariaColumnIndex,
    ariaSelected,
    ariaDescription: _description,
    columnId: _columnId,
    navigatable: _navigatable,
    ...attributes
  } = thProps ?? {};
  return (
    <th {...attributes} aria-sort={ariaSort} aria-label={ariaLabel} aria-colindex={ariaColumnIndex} aria-selected={ariaSelected}>
      <button
        type="button"
        className="nhsn-link__ds-table-sort"
        onClick={() => onSortChange?.({key, descending: active ? !sort.descending : false})}>
        {title}
        {active && <span aria-hidden="true">{sort.descending ? SORT_DESCENDING_MARK : SORT_ASCENDING_MARK}</span>}
      </button>
    </th>
  );
}

/**
 * The design's read-only and editable tables, on the Kendo Grid. Paging is the design's
 * pager under the grid, not Kendo's, so its text comes from the caller.
 */
export function DataTable({columns, rows, getRowKey, isRowInvalid, emptyLabel, paging, sort, onSortChange}: DataTableProps) {
  const keyedRows = useMemo(
    () => rows.map(row => ({...row, [DATA_TABLE_ROW_KEY]: getRowKey(row), [DATA_TABLE_INVALID_KEY]: isRowInvalid?.(row) ?? false})),
    [rows, getRowKey, isRowInvalid]
  );

  const sortState = useMemo(() => ({sort, onSortChange}), [sort, onSortChange]);

  return (
    <SortContext.Provider value={sortState}>
      <div className="nhsn-link__ds-table">
        <section className="nhsn-link__ds-table-scroll">
          <Grid data={keyedRows} dataItemKey={DATA_TABLE_ROW_KEY} rows={{data: MarkedRow}} scrollable="none">
            <GridNoRecords>{emptyLabel}</GridNoRecords>
            {columns.map(column => (
              <GridColumn
                key={column.key}
                field={column.key}
                title={column.label}
                width={column.width}
                cells={{data: NodeCell, ...(column.sortable && onSortChange ? {headerCell: SortHeaderCell} : {})}}
              />
            ))}
          </Grid>
        </section>
        {paging && paging.totalCount > paging.pageSize && (
          <Pager
            page={paging.page}
            pageSize={paging.pageSize}
            totalCount={paging.totalCount}
            onPageChange={paging.onPageChange}
            labels={paging.labels}
          />
        )}
      </div>
    </SortContext.Provider>
  );
}
