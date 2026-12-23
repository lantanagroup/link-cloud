import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {Checkbox} from './Checkbox';

describe('Checkbox', () => {
  it('is named by its label and reports a press and Space', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Checkbox label="Include inpatient encounters" checked={false} onChange={onChange} />);
    const box = screen.getByRole('checkbox', {name: 'Include inpatient encounters'});

    await user.click(box);
    expect(onChange).toHaveBeenLastCalledWith(true);
    box.focus();
    await user.keyboard(' ');
    expect(onChange).toHaveBeenCalledTimes(2);
  });

  it('links its error', () => {
    render(<Checkbox label="I confirm" checked={false} error="Confirm to continue." onChange={vi.fn()} />);
    const box = screen.getByRole('checkbox', {name: 'I confirm'});
    expect(document.getElementById(box.getAttribute('aria-describedby') ?? '')?.textContent).toBe('Confirm to continue.');
  });
});
