import {useMemo, useState} from 'react';
import type {ReactNode} from 'react';
import {DataGrid2} from '@nhsn/nhsn-react-core';
import {Grid, GridColumn} from '@progress/kendo-react-grid';
import type {GridCustomCellProps} from '@progress/kendo-react-grid';
import {LocalizationProvider, loadMessages} from '@progress/kendo-react-intl';

export interface DataTableColumn {
  key: string;
  label: string;
  sortable?: boolean;
  width?: string;
}

export type DataTableRow = Record<string, ReactNode>;

export interface DataTablePagerLabels {
  rowsPerPage: string;
  info: string;
  first: string;
  previous: string;
  next: string;
  last: string;
}

export interface DataTableServerPaging {
  page: number;
  pageSize: number;
  totalCount: number;
  onChange: (page: number, pageSize: number) => void;
}

export interface DataTableProps {
  columns: DataTableColumn[];
  rows: DataTableRow[];
  ariaLabel: string;
  getRowKey?: (row: DataTableRow, index: number) => string | number;
  pageSizes?: number[];
  pagerLabels?: DataTablePagerLabels;
  serverPaging?: DataTableServerPaging;
}

const ROW_KEY = '__nhsnRowKey';
const PAGER_LANGUAGE = 'nhsn-data-table';

function NodeCell({tdProps, dataItem, field}: GridCustomCellProps) {
  return <td {...tdProps}>{field ? (dataItem[field] as ReactNode) : null}</td>;
}

export function DataTable({columns, rows, ariaLabel, getRowKey, pageSizes, pagerLabels, serverPaging}: DataTableProps) {
  const [selectedState, setSelectedState] = useState({});
  const keyedRows = useMemo(
    () => rows.map((row, index) => ({...row, [ROW_KEY]: getRowKey ? getRowKey(row, index) : index})),
    [rows, getRowKey]
  );
  const paged = Boolean(pageSizes?.length && pagerLabels);
  useMemo(() => {
    if (pagerLabels) {
      loadMessages(
        {
          grid: {
            pagerItemsPerPage: pagerLabels.rowsPerPage,
            pagerInfo: pagerLabels.info,
            pagerFirstPage: pagerLabels.first,
            pagerPreviousPage: pagerLabels.previous,
            pagerNextPage: pagerLabels.next,
            pagerLastPage: pagerLabels.last
          }
        },
        PAGER_LANGUAGE
      );
    }
  }, [pagerLabels]);
  const serverGrid = serverPaging && (
    <div className="datagrid2__container">
      <Grid
        className="k-grid"
        data={keyedRows}
        dataItemKey={ROW_KEY}
        total={serverPaging.totalCount}
        skip={(serverPaging.page - 1) * serverPaging.pageSize}
        take={serverPaging.pageSize}
        scrollable="scrollable"
        pageable={{type: 'numeric', pageSizes, info: true, previousNext: true, buttonCount: 5}}
        onPageChange={event => serverPaging.onChange(Math.floor(event.page.skip / event.page.take) + 1, event.page.take)}>
        {columns.map(column => (
          <GridColumn key={column.key} field={column.key} title={column.label} width={column.width} sortable={false} cells={{data: NodeCell}} />
        ))}
      </Grid>
    </div>
  );
  const grid = serverGrid || (
    <DataGrid2
      local
      rows={keyedRows}
      orgId=""
      dataItemKey={ROW_KEY}
      filterable={false}
      selectedState={selectedState}
      setSelectedState={setSelectedState}
      pagerSettings={
        paged ? {type: 'numeric', pageSizes, info: true, previousNext: true, buttonCount: 5} : undefined
      }>
      {columns.map(column => (
        <GridColumn
          key={column.key}
          field={column.key}
          title={column.label}
          width={column.width}
          sortable={Boolean(column.sortable)}
          cells={{data: NodeCell}}
        />
      ))}
    </DataGrid2>
  );
  return (
    <div
      className={paged ? 'nhsn-link__ds-table nhsn-link__ds-core-table nhsn-link__ds-core-table--paged' : 'nhsn-link__ds-table nhsn-link__ds-core-table'}
      role="region"
      aria-label={ariaLabel}>
      {paged ? <LocalizationProvider language={PAGER_LANGUAGE}>{grid}</LocalizationProvider> : grid}
    </div>
  );
}
