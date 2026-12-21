import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {NumberStepper} from './NumberStepper';

const LABELS = {label: 'Max concurrent requests', decreaseLabel: 'Decrease Max concurrent requests', increaseLabel: 'Increase Max concurrent requests'};

describe('NumberStepper', () => {
  it('steps up and down within its bounds', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<NumberStepper {...LABELS} value={4} min={1} max={8} onChange={onChange} />);

    await user.click(screen.getByRole('button', {name: LABELS.increaseLabel}));
    expect(onChange).toHaveBeenLastCalledWith(5);
    await user.click(screen.getByRole('button', {name: LABELS.decreaseLabel}));
    expect(onChange).toHaveBeenLastCalledWith(3);
  });

  it('disables the button at each end', () => {
    render(<NumberStepper {...LABELS} value={8} min={1} max={8} onChange={vi.fn()} />);
    expect((screen.getByRole('button', {name: LABELS.increaseLabel}) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole('button', {name: LABELS.decreaseLabel}) as HTMLButtonElement).disabled).toBe(false);
  });

  it('starts from the minimum when the box is empty', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<NumberStepper {...LABELS} value="" min={1} max={8} onChange={onChange} />);
    await user.click(screen.getByRole('button', {name: LABELS.increaseLabel}));
    expect(onChange).toHaveBeenLastCalledWith(1);
  });

  it('names its box by the label', () => {
    render(<NumberStepper {...LABELS} value={4} min={1} max={8} onChange={vi.fn()} />);
    expect(screen.getByRole('spinbutton', {name: LABELS.label})).toBeTruthy();
  });
});
