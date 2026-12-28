import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {DataTable, Pager, visiblePages} from './DataTable';
import type {DataTableRow} from './DataTable';

const COLUMNS = [
  {key: 'name', label: 'Location'},
  {key: 'code', label: 'HSLOC code'}
];

const ROWS: DataTableRow[] = [
  {id: 'icu', name: 'ICU West', code: '1025-6'},
  {id: 'ed', name: 'Emergency', code: ''}
];

const PAGER = {
  ariaLabel: 'Location pages',
  range: (from: number, to: number, total: number) => `Showing ${from}–${to} of ${total}`,
  page: (page: number) => `Page ${page}`,
  previous: 'Previous page',
  next: 'Next page'
};

const getRowKey = (row: DataTableRow) => String(row.id);

describe('DataTable', () => {
  it('shows its columns and cells', () => {
    render(<DataTable columns={COLUMNS} rows={ROWS} getRowKey={getRowKey} emptyLabel="No locations." />);
    expect(screen.getByRole('columnheader', {name: 'HSLOC code'})).toBeTruthy();
    expect(screen.getByText('ICU West')).toBeTruthy();
  });

  it('says when there are no rows', () => {
    render(<DataTable columns={COLUMNS} rows={[]} getRowKey={getRowKey} emptyLabel="No locations." />);
    expect(screen.getByText('No locations.')).toBeTruthy();
  });

  // The invalid look is a class on the row; there is no role or state for it.
  it('marks the rows the caller says are invalid', () => {
    render(
      <DataTable
        columns={COLUMNS}
        rows={ROWS}
        getRowKey={getRowKey}
        isRowInvalid={row => row.code === ''}
        emptyLabel="No locations."
      />
    );
    expect(screen.getByText('Emergency').closest('tr')?.classList.contains('nhsn-link__ds-table-row--invalid')).toBe(true);
    expect(screen.getByText('ICU West').closest('tr')?.classList.contains('nhsn-link__ds-table-row--invalid')).toBe(false);
  });

  it('pages with the design pager when there is more than one page', async () => {
    const user = userEvent.setup();
    const onPageChange = vi.fn();
    render(
      <DataTable
        columns={COLUMNS}
        rows={ROWS}
        getRowKey={getRowKey}
        emptyLabel="No locations."
        paging={{page: 1, pageSize: 2, totalCount: 5, onPageChange, labels: PAGER}}
      />
    );
    expect(screen.getByText('Showing 1–2 of 5')).toBeTruthy();
    await user.click(screen.getByRole('button', {name: 'Page 3'}));
    expect(onPageChange).toHaveBeenLastCalledWith(3);
  });
});

const LABELS = {
  ariaLabel: 'Patient pages',
  range: (from: number, to: number, total: number) => `${from}–${to} of ${total}`,
  page: (page: number) => `Page ${page}`,
  previous: 'Previous page',
  next: 'Next page'
};

describe('visiblePages', () => {
  it('keeps the current page in the middle where it can', () => {
    expect(visiblePages(5, 10)).toEqual([3, 4, 5, 6, 7]);
  });

  it('stops at either end', () => {
    expect(visiblePages(1, 10)).toEqual([1, 2, 3, 4, 5]);
    expect(visiblePages(10, 10)).toEqual([6, 7, 8, 9, 10]);
    expect(visiblePages(2, 3)).toEqual([1, 2, 3]);
  });
});

describe('Pager', () => {
  it('marks the current page and disables Previous on the first', () => {
    render(<Pager page={1} pageSize={10} totalCount={48} onPageChange={vi.fn()} labels={LABELS} />);
    expect(screen.getByRole('navigation', {name: 'Patient pages'})).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Page 1'}).getAttribute('aria-current')).toBe('page');
    expect((screen.getByRole('button', {name: 'Previous page'}) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.getByText('1–10 of 48')).toBeTruthy();
  });
});

describe('DataTable sorting', () => {
  const SORTABLE = [
    {key: 'name', label: 'Location', sortable: true},
    {key: 'code', label: 'HSLOC code'}
  ];

  it('makes only the sortable headers buttons, and marks the sorted one', () => {
    render(
      <DataTable columns={SORTABLE} rows={ROWS} getRowKey={getRowKey} emptyLabel="None." sort={{key: 'name', descending: false}} onSortChange={vi.fn()} />
    );

    expect(screen.getByRole('button', {name: /Location/})).toBeTruthy();
    expect(screen.queryByRole('button', {name: /HSLOC code/})).toBeNull();
    expect(screen.getByRole('columnheader', {name: /Location/}).getAttribute('aria-sort')).toBe('ascending');
    expect(screen.getByRole('columnheader', {name: /HSLOC code/}).getAttribute('aria-sort')).toBe('none');
  });

  it('asks for ascending on a new column and flips the direction on the sorted one', async () => {
    const user = userEvent.setup();
    const onSortChange = vi.fn();
    const {rerender} = render(
      <DataTable columns={SORTABLE} rows={ROWS} getRowKey={getRowKey} emptyLabel="None." sort={{key: 'code', descending: true}} onSortChange={onSortChange} />
    );

    await user.click(screen.getByRole('button', {name: 'Location'}));
    expect(onSortChange).toHaveBeenLastCalledWith({key: 'name', descending: false});

    rerender(
      <DataTable columns={SORTABLE} rows={ROWS} getRowKey={getRowKey} emptyLabel="None." sort={{key: 'name', descending: false}} onSortChange={onSortChange} />
    );
    await user.click(screen.getByRole('button', {name: /Location/}));
    expect(onSortChange).toHaveBeenLastCalledWith({key: 'name', descending: true});
  });

  it('gives a sortable header real aria attributes and no props React has to reject', () => {
    const errors = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    render(
      <DataTable columns={SORTABLE} rows={ROWS} getRowKey={getRowKey} emptyLabel="None." sort={{key: 'name', descending: false}} onSortChange={vi.fn()} />
    );

    const header = screen.getByRole('columnheader', {name: /Location/});
    expect(header.getAttribute('aria-colindex')).toBe('1');
    expect(errors.mock.calls.filter(([message]) => /React does not recognize|Unknown event handler|Invalid DOM property/.test(String(message)))).toEqual([]);
    errors.mockRestore();
  });

  it('keeps plain headers when no one listens for sorting', () => {
    render(<DataTable columns={SORTABLE} rows={ROWS} getRowKey={getRowKey} emptyLabel="None." />);

    expect(screen.queryByRole('button', {name: /Location/})).toBeNull();
  });
});
