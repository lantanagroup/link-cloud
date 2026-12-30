import {fireEvent, render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {useState} from 'react';
import {describe, expect, it, vi} from 'vitest';
import {TypeAhead} from './TypeAhead';

const FOUND = [
  {value: 'snomed|32485007', label: 'SNOMED 32485007 · Hospital admission'},
  {value: 'cpt|99221', label: 'CPT 99221 · Initial inpatient care'}
];

function renderTypeAhead(props: Partial<React.ComponentProps<typeof TypeAhead>> = {}) {
  const handlers = {onSearch: vi.fn(), onChange: vi.fn()};
  render(
    <TypeAhead label="CPT or SNOMED code" value={null} options={[]} noOptionsText="Type at least 3 characters" {...handlers} {...props} />
  );
  return handlers;
}

describe('TypeAhead', () => {
  it('is named by its label and reports what is typed', async () => {
    const user = userEvent.setup();
    const {onSearch} = renderTypeAhead({placeholder: 'Type to search…'});

    await user.type(screen.getByRole('combobox', {name: 'CPT or SNOMED code'}), 'hos');

    expect(onSearch).toHaveBeenLastCalledWith('hos');
    expect(screen.getByPlaceholderText('Type to search…')).toBeTruthy();
  });

  it('lists the options as given, without filtering them, and reports the choice', async () => {
    const user = userEvent.setup();
    const {onChange} = renderTypeAhead({options: FOUND});

    await user.type(screen.getByRole('combobox', {name: 'CPT or SNOMED code'}), 'zzz');
    const listbox = await screen.findByRole('listbox');
    await user.click(within(listbox).getByText('CPT 99221 · Initial inpatient care'));

    expect(onChange).toHaveBeenCalledWith(FOUND[1]);
  });

  it('shows the saved choice although it is not among the options', () => {
    renderTypeAhead({value: FOUND[0]});

    expect(screen.getByDisplayValue('SNOMED 32485007 · Hospital admission')).toBeTruthy();
  });

  it('says why the list is empty', async () => {
    const user = userEvent.setup();
    renderTypeAhead({noOptionsText: 'No codes match “zzz”'});

    await user.type(screen.getByRole('combobox', {name: 'CPT or SNOMED code'}), 'zzz');

    expect(await screen.findByText('No codes match “zzz”')).toBeTruthy();
  });

  it('shows its error', () => {
    renderTypeAhead({error: 'Missing CPT or SNOMED code.'});
    expect(screen.getByRole('combobox').getAttribute('aria-invalid')).toBe('true');

    expect(screen.getByText('Missing CPT or SNOMED code.')).toBeTruthy();
  });

  it('keeps showing the chosen option after it is clicked, and lists it when opened with nothing typed', async () => {
    const user = userEvent.setup();
    function Harness() {
      const [text, setText] = useState('');
      const [chosen, setChosen] = useState<(typeof FOUND)[number] | null>(null);
      return (
        <TypeAhead
          label="CPT or SNOMED code"
          value={chosen}
          options={text.length >= 3 ? FOUND : []}
          noOptionsText="Type at least 3 characters"
          onSearch={setText}
          onChange={option => setChosen(option)}
        />
      );
    }
    render(<Harness />);
    const box = screen.getByRole('combobox', {name: 'CPT or SNOMED code'}) as HTMLInputElement;

    await user.type(box, 'hos');
    await user.click(within(await screen.findByRole('listbox')).getByText('CPT 99221 · Initial inpatient care'));
    expect(box.value).toBe('CPT 99221 · Initial inpatient care');

    await user.click(box);
    await user.tab();
    expect(box.value).toBe('CPT 99221 · Initial inpatient care');
  });

  it('reports null when the choice is cleared', async () => {
    const user = userEvent.setup();
    const {onChange} = renderTypeAhead({value: FOUND[0]});

    await user.clear(screen.getByRole('combobox', {name: 'CPT or SNOMED code'}));

    expect(onChange).toHaveBeenLastCalledWith(null);
  });

  it('chooses the first result on Enter without the arrow keys, though it does not start with the typed text', async () => {
    const user = userEvent.setup();
    const {onChange} = renderTypeAhead({options: FOUND});

    const box = screen.getByRole('combobox', {name: 'CPT or SNOMED code'});
    await user.type(box, 'admission');
    fireEvent.keyDown(box, {key: 'Enter', code: 'Enter', keyCode: 13});

    expect(onChange).toHaveBeenCalledWith(FOUND[0]);
  });

  it('does not clear the choice when the box loses focus with text typed', async () => {
    const user = userEvent.setup();
    const {onChange} = renderTypeAhead({value: FOUND[0], options: FOUND});

    await user.type(screen.getByRole('combobox', {name: 'CPT or SNOMED code'}), 'x');
    await user.tab();

    expect(onChange).not.toHaveBeenCalledWith(null);
  });

  it.each([null, FOUND[0]])('empties text that matches nothing from the clear button (chosen: %o)', async value => {
    const user = userEvent.setup();
    renderTypeAhead({value});
    const box = screen.getByRole('combobox', {name: 'CPT or SNOMED code'}) as HTMLInputElement;
    await user.clear(box);
    await user.type(box, 'zzzz');

    await user.click(document.querySelector('.k-clear-value') as HTMLElement);

    expect(box.value).not.toContain('zzzz');
  });

  it.each([
    ['ArrowDown', 40],
    ['ArrowUp', 38]
  ])('only opens a closed list on %s', async (key, keyCode) => {
    const {onChange} = renderTypeAhead({value: FOUND[0], options: FOUND});
    const box = screen.getByRole('combobox', {name: 'CPT or SNOMED code'}) as HTMLInputElement;
    box.focus();

    fireEvent.keyDown(box, {key, code: key, keyCode});

    expect(await screen.findByRole('listbox')).toBeTruthy();
    expect(box.value).toBe(FOUND[0].label);
    expect(onChange).not.toHaveBeenCalled();
  });

  it('opens its list in the component root, outside a scroll region that would clip it', async () => {
    const user = userEvent.setup();
    const {container} = render(
      <div className="nhsn-link">
        <section className="nhsn-link__ds-table-scroll">
          <TypeAhead label="L" value={null} options={FOUND} noOptionsText="-" onSearch={vi.fn()} onChange={vi.fn()} />
        </section>
      </div>
    );

    await user.type(screen.getByRole('combobox', {name: 'L'}), 'hos');

    const listbox = await screen.findByRole('listbox');
    expect(container.querySelector('.nhsn-link__ds-table-scroll')?.contains(listbox)).toBe(false);
  });

  describe('onScrollEnd', () => {
    function scrollTo(list: HTMLElement, scrollTop: number) {
      Object.defineProperty(list, 'clientHeight', {configurable: true, value: 100});
      Object.defineProperty(list, 'scrollHeight', {configurable: true, value: 300});
      list.scrollTop = scrollTop;
      fireEvent.scroll(list);
    }

    it('is called when its open list is scrolled to the end, not before', async () => {
      const user = userEvent.setup();
      const onScrollEnd = vi.fn();
      renderTypeAhead({options: FOUND, onScrollEnd});

      await user.type(screen.getByRole('combobox', {name: 'CPT or SNOMED code'}), 'hos');
      const list = (await screen.findByRole('listbox')).parentElement as HTMLElement;
      scrollTo(list, 50);
      expect(onScrollEnd).not.toHaveBeenCalled();
      scrollTo(list, 190);

      expect(onScrollEnd).toHaveBeenCalledTimes(1);
    });

    it('is not called for the list of another instance sharing the popup container', async () => {
      const user = userEvent.setup();
      const first = vi.fn();
      const second = vi.fn();
      const container = document.createElement('div');
      document.body.appendChild(container);
      render(
        <>
          <TypeAhead
            label="First"
            value={null}
            options={FOUND}
            noOptionsText="-"
            onSearch={vi.fn()}
            onChange={vi.fn()}
            popupContainer={container}
            onScrollEnd={first}
          />
          <TypeAhead
            label="Second"
            value={null}
            options={FOUND}
            noOptionsText="-"
            onSearch={vi.fn()}
            onChange={vi.fn()}
            popupContainer={container}
            onScrollEnd={second}
          />
        </>
      );

      await user.type(screen.getByRole('combobox', {name: 'Second'}), 'hos');
      scrollTo((await screen.findByRole('listbox')).parentElement as HTMLElement, 190);

      expect(second).toHaveBeenCalledTimes(1);
      expect(first).not.toHaveBeenCalled();
      container.remove();
    });
  });

  it('clears the choice from the clear button', async () => {
    const user = userEvent.setup();
    const {onChange} = renderTypeAhead({value: FOUND[0], options: FOUND});

    await user.click(document.querySelector('.k-clear-value') as HTMLElement);

    expect(onChange).toHaveBeenCalledWith(null);
  });

  it('keeps the typed text when the box loses focus, until a choice is made', async () => {
    const user = userEvent.setup();
    render(
      <>
        <TypeAhead label="L" value={null} options={FOUND} noOptionsText="none" onSearch={() => {}} onChange={() => {}} />
        <button type="button">other</button>
      </>
    );
    const box = screen.getByRole('combobox', {name: 'L'}) as HTMLInputElement;

    await user.type(box, 'admission');
    await user.click(screen.getByRole('button', {name: 'other'}));

    expect(box.value).toBe('admission');
  });

  it('does not choose an option just because the arrow keys moved to it; Enter chooses the focused one', async () => {
    const user = userEvent.setup();
    const {onChange} = renderTypeAhead({options: FOUND});
    const box = screen.getByRole('combobox', {name: 'CPT or SNOMED code'});
    await user.type(box, 'adm');

    fireEvent.keyDown(box, {key: 'ArrowDown', code: 'ArrowDown', keyCode: 40});
    expect(onChange).not.toHaveBeenCalled();

    fireEvent.keyDown(box, {key: 'Enter', code: 'Enter', keyCode: 13});
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onChange).toHaveBeenCalledWith(FOUND[1]);
  });

  it('chooses the first result when it is clicked', async () => {
    const user = userEvent.setup();
    const {onChange} = renderTypeAhead({options: FOUND});

    await user.type(screen.getByRole('combobox', {name: 'CPT or SNOMED code'}), 'adm');
    await user.click(within(screen.getByRole('listbox')).getAllByRole('option')[0]);

    expect(onChange).toHaveBeenCalledWith(FOUND[0]);
  });

  it('empties the box when the typed text is cleared, not back to its first letter', async () => {
    const user = userEvent.setup();
    renderTypeAhead({options: FOUND});
    const box = screen.getByRole('combobox', {name: 'CPT or SNOMED code'}) as HTMLInputElement;

    await user.type(box, 'hospital');
    await user.clear(box);
    expect(box.value).toBe('');

    await user.type(box, 'ab');
    await user.type(box, '{Backspace}{Backspace}');
    expect(box.value).toBe('');
  });
});
