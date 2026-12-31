import {fireEvent, render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {Select} from './Select';

const ZONES = [
  {value: 'America/New_York', label: 'America/New York'},
  {value: 'America/Chicago', label: 'America/Chicago'},
  {value: 'America/Denver', label: 'America/Denver'}
];

describe('Select', () => {
  it('marks its box invalid only while it has an error', () => {
    const select = (error?: string) => <Select label="Location code" options={ZONES} value="" error={error} onChange={vi.fn()} />;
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

  it('shows the placeholder in the empty box, not as a row in the list', async () => {
    const user = userEvent.setup();
    render(<Select label="Facility time zone" options={ZONES} value="" placeholder="Choose a time zone…" onChange={vi.fn()} />);
    const box = screen.getByRole('combobox', {name: 'Facility time zone'});
    expect(box.textContent).toContain('Choose a time zone…');

    await user.click(box);

    const listbox = await screen.findByRole('listbox');
    expect(within(listbox).getAllByRole('option')).toHaveLength(ZONES.length);
    expect(document.querySelector('.k-list-optionlabel')).toBeNull();
  });

  it('opens its list in the component root, outside a scroll region that would clip it', async () => {
    const user = userEvent.setup();
    const {container} = render(
      <div className="nhsn-link">
        <section className="nhsn-link__ds-table-scroll">
          <Select label="HSLOC code" options={ZONES} value="" onChange={vi.fn()} />
        </section>
      </div>
    );

    await user.click(screen.getByRole('combobox', {name: 'HSLOC code'}));
    const listbox = await screen.findByRole('listbox');
    expect(container.querySelector('.nhsn-link')?.contains(listbox)).toBe(true);
    expect(container.querySelector('.nhsn-link__ds-table-scroll')?.contains(listbox)).toBe(false);
  });

  describe('keyboard', () => {
    const KEY_CODES = {ArrowUp: 38, ArrowDown: 40, ArrowLeft: 37, ArrowRight: 39, Home: 36, End: 35, Enter: 13, Escape: 27};

    function renderZones() {
      const onChange = vi.fn();
      render(<Select label="Facility time zone" options={ZONES} value="America/Chicago" onChange={onChange} />);
      const box = screen.getByRole('combobox', {name: 'Facility time zone'});
      box.focus();
      const press = (key: keyof typeof KEY_CODES) => fireEvent.keyDown(box, {key, code: key, keyCode: KEY_CODES[key]});
      return {box, onChange, press};
    }

    it.each(['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Home', 'End'] as const)('only opens a closed list on %s', async key => {
      const {box, onChange, press} = renderZones();

      press(key);

      expect(await screen.findByRole('listbox')).toBeTruthy();
      expect(box.textContent).toContain('America/Chicago');
      expect(onChange).not.toHaveBeenCalled();
    });

    it('moves the highlight in an open list and chooses it on Enter', async () => {
      const {onChange, press} = renderZones();
      press('ArrowDown');
      await screen.findByRole('listbox');

      press('ArrowDown');
      expect(onChange).not.toHaveBeenCalled();
      press('Enter');

      expect(onChange).toHaveBeenCalledTimes(1);
      expect(onChange).toHaveBeenCalledWith('America/Denver');
    });

    it('chooses the highlighted option when it is clicked', async () => {
      const user = userEvent.setup();
      const {onChange, press} = renderZones();
      press('ArrowDown');
      const listbox = await screen.findByRole('listbox');
      press('ArrowDown');

      await user.click(within(listbox).getByText('America/Denver'));

      expect(onChange).toHaveBeenCalledWith('America/Denver');
    });

    it.each(['Escape', 'Tab'])('keeps the value when the list is left with %s', async key => {
      const user = userEvent.setup();
      const {box, onChange, press} = renderZones();
      press('ArrowDown');
      await screen.findByRole('listbox');
      press('ArrowDown');

      if (key === 'Tab') {
        await user.tab();
      } else {
        press('Escape');
      }

      expect(onChange).not.toHaveBeenCalled();
      expect(box.textContent).toContain('America/Chicago');
    });
  });
});
