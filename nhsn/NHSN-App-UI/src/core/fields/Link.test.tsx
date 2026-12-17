import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {Link} from './Link';
import {ARIA_HAS_POPUP} from '../shared/appConstants';

describe('Link', () => {
  it('is named by its label and says it opens a dialog', () => {
    render(<Link label="Identify your experts" onClick={vi.fn()} />);
    const link = screen.getByRole('button', {name: 'Identify your experts'});
    expect(link.getAttribute('aria-haspopup')).toBe(ARIA_HAS_POPUP.DIALOG);
  });

  it('takes a fuller name when one is given', () => {
    render(<Link label="Identify your experts" ariaLabel="Learn more: Identify your experts" onClick={vi.fn()} />);
    expect(screen.getByRole('button', {name: 'Learn more: Identify your experts'})).toBeTruthy();
  });

  it('opens the topic on a press and from the keyboard', async () => {
    const user = userEvent.setup();
    const onClick = vi.fn();
    render(<Link label="Identify your experts" onClick={onClick} />);

    await user.click(screen.getByRole('button', {name: 'Identify your experts'}));
    await user.keyboard('{Enter}');
    expect(onClick).toHaveBeenCalledTimes(2);
  });
});
