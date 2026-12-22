import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {ChipGroup} from './ChipGroup';

const MEASURES = [
  {value: 'hypo', label: 'Hypoglycemia', count: 12},
  {value: 'ae', label: 'Adverse events', tag: 'Soon', disabled: true},
  {value: 'aki', label: 'Acute kidney injury'}
];

describe('ChipGroup', () => {
  it('toggles chips on and off when several may be chosen', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<ChipGroup legend="Measures" options={MEASURES} selected={['hypo']} onChange={onChange} />);

    await user.click(screen.getByRole('checkbox', {name: /Acute kidney injury/}));
    expect(onChange).toHaveBeenLastCalledWith(['hypo', 'aki']);
    await user.click(screen.getByRole('checkbox', {name: /Hypoglycemia/}));
    expect(onChange).toHaveBeenLastCalledWith([]);
  });

  it('is a single choice of radios when not multiple', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<ChipGroup legend="Range" options={MEASURES} selected={['hypo']} multiple={false} onChange={onChange} />);

    await user.click(screen.getByRole('radio', {name: /Acute kidney injury/}));
    expect(onChange).toHaveBeenLastCalledWith(['aki']);
  });

  it('cannot choose a disabled chip', () => {
    render(<ChipGroup legend="Measures" options={MEASURES} selected={[]} onChange={vi.fn()} />);
    expect((screen.getByRole('checkbox', {name: /Adverse events/}) as HTMLInputElement).disabled).toBe(true);
  });
});
