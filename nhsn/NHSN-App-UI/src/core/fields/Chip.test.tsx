import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {Chip} from './Chip';
import {CHIP_TONE, TASK_STATUS} from '../shared/appConstants';

describe('Chip', () => {
  it('shows a task state in text, with its mark hidden', () => {
    const {container} = render(<Chip label="Complete" status={TASK_STATUS.DONE} />);
    expect(screen.getByText('Complete')).toBeTruthy();
    expect(container.querySelector('[aria-hidden="true"]')).toBeTruthy();
  });

  it('removes itself from a named button', async () => {
    const user = userEvent.setup();
    const onRemove = vi.fn();
    render(<Chip label="1234" onRemove={onRemove} removeLabel="Remove 1234" />);

    await user.click(screen.getByRole('button', {name: 'Remove 1234'}));
    expect(onRemove).toHaveBeenCalledTimes(1);
  });

  it('draws a plain chip with its icon at the size asked for', () => {
    const {container} = render(<Chip label="Needs EHR Mapping Analyst" tone={CHIP_TONE.PLAIN} icon="expertMapping" iconSize={16} />);
    expect(container.querySelector('.nhsn-link__ds-chip--plain')).toBeTruthy();
    expect(container.querySelector('svg')?.getAttribute('height')).toBe('16');
  });
});
