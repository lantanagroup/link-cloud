import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {CheckboxGroup} from './CheckboxGroup';

const LABELS = {
  selectAll: 'Select all',
  clear: 'Clear',
  selectedCount: (selected: number, total: number) => `${selected} of ${total} selected`
};

const FIVE = [
  {value: 'empi', label: 'Enterprise identifier (EMPI)', description: 'Shared across facilities'},
  {value: 'legacy', label: 'Legacy MRN'},
  {value: 'facility', label: 'Facility-specific MRN'},
  {value: 'visit', label: 'Visit identifier', disabled: true},
  {value: 'other', label: 'Other identifier'}
];
const THREE = FIVE.slice(0, 3);

describe('CheckboxGroup', () => {
  it('names the group and shows each option with its description', () => {
    render(<CheckboxGroup legend="Select all that apply" options={THREE} selected={[]} onChange={vi.fn()} labels={LABELS} />);

    expect(screen.getByRole('group', {name: /Select all that apply/})).toBeTruthy();
    expect(screen.getAllByRole('checkbox')).toHaveLength(3);
    expect(screen.getByText('Shared across facilities')).toBeTruthy();
  });

  it('adds and removes an option from the chosen values', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<CheckboxGroup legend="Kinds" options={THREE} selected={['empi']} onChange={onChange} labels={LABELS} />);

    await user.click(screen.getByRole('checkbox', {name: /Legacy MRN/}));
    expect(onChange).toHaveBeenLastCalledWith(['empi', 'legacy']);
    await user.click(screen.getByRole('checkbox', {name: /Enterprise identifier/}));
    expect(onChange).toHaveBeenLastCalledWith([]);
  });

  it('shows no Select all row under five options', () => {
    render(<CheckboxGroup legend="Kinds" options={THREE} selected={[]} onChange={vi.fn()} labels={LABELS} />);
    expect(screen.queryByRole('button', {name: 'Select all'})).toBeNull();
    expect(screen.queryByText(/selected$/)).toBeNull();
  });

  it('shows the count from five options, and Clear only once something is chosen', () => {
    const {rerender} = render(<CheckboxGroup legend="Kinds" options={FIVE} selected={[]} onChange={vi.fn()} labels={LABELS} />);
    expect(screen.getByText('0 of 5 selected')).toBeTruthy();
    expect(screen.queryByRole('button', {name: 'Clear'})).toBeNull();

    rerender(<CheckboxGroup legend="Kinds" options={FIVE} selected={['empi', 'legacy']} onChange={vi.fn()} labels={LABELS} />);
    expect(screen.getByText('2 of 5 selected')).toBeTruthy();
    expect(screen.getByRole('button', {name: 'Clear'})).toBeTruthy();
  });

  it('selects every option that can be chosen, in list order', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<CheckboxGroup legend="Kinds" options={FIVE} selected={['other']} onChange={onChange} labels={LABELS} />);

    await user.click(screen.getByRole('button', {name: 'Select all'}));
    expect(onChange).toHaveBeenLastCalledWith(['empi', 'legacy', 'facility', 'other']);
  });

  it('clears the chosen options but leaves a disabled one as it was', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<CheckboxGroup legend="Kinds" options={FIVE} selected={['empi', 'visit']} onChange={onChange} labels={LABELS} />);

    await user.click(screen.getByRole('button', {name: 'Clear'}));
    expect(onChange).toHaveBeenLastCalledWith(['visit']);
  });

  it('cannot choose a disabled option', () => {
    render(<CheckboxGroup legend="Kinds" options={FIVE} selected={[]} onChange={vi.fn()} labels={LABELS} />);
    expect((screen.getByRole('checkbox', {name: /Visit identifier/}) as HTMLInputElement).disabled).toBe(true);
  });

  it('shows the error and marks the group invalid', () => {
    render(<CheckboxGroup legend="Kinds" options={THREE} selected={[]} onChange={vi.fn()} labels={LABELS} error="Select at least one." />);

    expect(screen.getByText('Select at least one.')).toBeTruthy();
    expect(screen.getByRole('group', {name: /Kinds/}).getAttribute('aria-invalid')).toBe('true');
  });
});
