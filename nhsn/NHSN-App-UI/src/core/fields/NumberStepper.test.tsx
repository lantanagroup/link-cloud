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

  it.each(['-9', '12'])('passes on a typed %s instead of correcting it', async typed => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<NumberStepper {...LABELS} value="" min={1} max={8} onChange={onChange} />);
    await user.type(screen.getByRole('spinbutton'), typed);
    await user.keyboard('{Enter}');
    expect(onChange).toHaveBeenLastCalledWith(Number(typed));
  });

  it('brings an out-of-range value back into range from the buttons', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<NumberStepper {...LABELS} value={-9} min={1} max={8} onChange={onChange} />);
    await user.click(screen.getByRole('button', {name: LABELS.increaseLabel}));
    expect(onChange).toHaveBeenLastCalledWith(1);
  });

  it.each([
    [1, '{ArrowDown}'],
    [8, '{ArrowUp}']
  ])('stops the arrow keys at the limit %d', async (value, key) => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<NumberStepper {...LABELS} value={value} min={1} max={8} onChange={onChange} />);
    await user.click(screen.getByRole('spinbutton'));
    await user.keyboard(key);
    expect(onChange).not.toHaveBeenCalled();
  });

  it('marks its box invalid only while it has an error', () => {
    const stepper = (error?: string) => (
      <NumberStepper label="Retries" value={3} onChange={vi.fn()} min={1} max={8} decreaseLabel="Less" increaseLabel="More" error={error} />
    );
    const {rerender} = render(stepper('Out of range.'));
    const box = screen.getByRole('spinbutton', {name: /Retries/});
    expect(box.getAttribute('aria-invalid')).toBe('true');
    rerender(stepper());
    expect(box.hasAttribute('aria-invalid')).toBe(false);
  });

  it('names its box by the label', () => {
    render(<NumberStepper {...LABELS} value={4} min={1} max={8} onChange={vi.fn()} />);
    const box = screen.getByRole('spinbutton', {name: LABELS.label});
    expect(box.getAttribute('aria-valuemin')).toBe('1');
    expect(box.getAttribute('aria-valuemax')).toBe('8');
  });
});
