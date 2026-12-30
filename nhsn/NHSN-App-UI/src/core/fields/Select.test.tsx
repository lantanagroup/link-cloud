import {render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {Select} from './Select';

const ZONES = [
  {value: 'America/New_York', label: 'America/New York'},
  {value: 'America/Chicago', label: 'America/Chicago'},
  {value: 'America/Denver', label: 'America/Denver'}
];

describe('Select', () => {
  it.each([false, true])('marks its box invalid only while it has an error (searchable: %s)', searchable => {
    const select = (error?: string) => <Select label="Location code" options={ZONES} value="" searchable={searchable} error={error} onChange={vi.fn()} />;
    const {rerender} = render(select('Choose a code.'));
    const box = screen.getByRole('combobox');
    expect(box.getAttribute('aria-invalid')).toBe('true');
    rerender(select());
    expect(box.hasAttribute('aria-invalid')).toBe(false);
  });

  it('is named by its label and shows the chosen option', () => {
    render(<Select label="Facility time zone" options={ZONES} value="America/Chicago" onChange={vi.fn()} />);
    const select = screen.getByRole('combobox', {name: 'Facility time zone'});
    expect(select.textContent).toContain('America/Chicago');
  });

  it('opens its list inside the field and reports the choice', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    const {container} = render(<Select label="Facility time zone" options={ZONES} value="" placeholder="Choose a time zone…" onChange={onChange} />);

    await user.click(screen.getByRole('combobox', {name: 'Facility time zone'}));
    const listbox = await screen.findByRole('listbox');
    expect(container.contains(listbox)).toBe(true);
    await user.click(within(listbox).getByText('America/Denver'));
    expect(onChange).toHaveBeenLastCalledWith('America/Denver');
  });

  it('filters as you type when searchable', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Select label="Location code" options={ZONES} value="" searchable onChange={onChange} />);

    await user.type(screen.getByRole('combobox', {name: 'Location code'}), 'den');
    const listbox = await screen.findByRole('listbox');
    expect(within(listbox).queryByText('America/Chicago')).toBeNull();
    await user.click(within(listbox).getByText('America/Denver'));
    expect(onChange).toHaveBeenLastCalledWith('America/Denver');
  });

  it('hands the typed text to onSearch and leaves the options unfiltered', async () => {
    const user = userEvent.setup();
    const onSearch = vi.fn();
    render(<Select label="Location code" options={ZONES} value="" searchable onSearch={onSearch} onChange={vi.fn()} />);

    await user.type(screen.getByRole('combobox', {name: 'Location code'}), 'den');
    const listbox = await screen.findByRole('listbox');
    expect(onSearch).toHaveBeenLastCalledWith('den');
    expect(within(listbox).getByText('America/Chicago')).toBeTruthy();
  });

  it('opens its list in the component root, outside a scroll region that would clip it', async () => {
    const user = userEvent.setup();
    const {container} = render(
      <div className="nhsn-link">
        <section className="nhsn-link__ds-table-scroll">
          <Select label="HSLOC code" options={ZONES} value="" searchable onChange={vi.fn()} />
        </section>
      </div>
    );

    await user.type(screen.getByRole('combobox', {name: 'HSLOC code'}), 'a');
    const listbox = await screen.findByRole('listbox');
    expect(container.querySelector('.nhsn-link')?.contains(listbox)).toBe(true);
    expect(container.querySelector('.nhsn-link__ds-table-scroll')?.contains(listbox)).toBe(false);
  });
});
