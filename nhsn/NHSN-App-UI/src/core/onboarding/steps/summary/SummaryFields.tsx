import {DataTable, type DataTableRow} from '../../../fields';
import {SUMMARY_ROW_KEY} from './constants';
import type {SummaryCell, SummaryRow, SummaryTable} from './types';

export interface SummaryFieldsProps {
  rows: SummaryRow[];
  tables: SummaryTable[];
  notSetLabel: string;
  emptyTableLabel: string;
}

export function NotSet({label}: {label: string}) {
  return <span className="nhsn-link__summary-not-set">{label}</span>;
}

export function SummaryFields({rows, tables, notSetLabel, emptyTableLabel}: SummaryFieldsProps) {
  const cell = (value: SummaryCell) => value ?? <NotSet label={notSetLabel} />;

  return (
    <>
      {rows.length > 0 && (
        <dl className="nhsn-link__summary-fields">
          {rows.map(row => (
            <div key={row.label} className={row.wide ? 'nhsn-link__summary-field nhsn-link__summary-field--wide' : 'nhsn-link__summary-field'}>
              <dt>{row.label}</dt>
              <dd>{cell(row.value)}</dd>
            </div>
          ))}
        </dl>
      )}
      {tables.map(table => (
        <div key={table.title} className="nhsn-link__summary-table">
          <p className="nhsn-link__summary-table-title">{table.title}</p>
          {table.rows.length > 0 ? (
            <DataTable
              columns={table.columns}
              rows={table.rows.map(
                (row, index): DataTableRow => ({
                  ...Object.fromEntries(table.columns.map(column => [column.key, cell(row[column.key])])),
                  [SUMMARY_ROW_KEY]: String(index)
                })
              )}
              getRowKey={row => String(row[SUMMARY_ROW_KEY])}
              emptyLabel={emptyTableLabel}
            />
          ) : (
            <p className="nhsn-link__summary-empty">
              <NotSet label={emptyTableLabel} />
            </p>
          )}
        </div>
      ))}
    </>
  );
}
