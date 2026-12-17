import type {FormEvent} from 'react';
import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {Button} from './Button';
import {ICON_NAME} from './fieldConstants';
import {ARIA_HAS_POPUP, BUTTON_SIZE, BUTTON_VARIANT} from '../shared/appConstants';

describe('Button', () => {
  it('is named by its label alone, with its icons hidden', () => {
    render(<Button label="Get Started" iconLeft={ICON_NAME.HELP} onClick={vi.fn()} />);
    expect(screen.getByRole('button', {name: 'Get Started'})).toBeTruthy();
  });

  it('runs onClick on a press, Enter and Space', async () => {
    const user = userEvent.setup();
    const onClick = vi.fn();
    render(<Button label="Get Started" onClick={onClick} />);

    await user.click(screen.getByRole('button', {name: 'Get Started'}));
    await user.keyboard('{Enter}');
    await user.keyboard(' ');
    expect(onClick).toHaveBeenCalledTimes(3);
  });

  it('says when it opens a dialog', () => {
    render(
      <Button label="Help" variant={BUTTON_VARIANT.TERTIARY} size={BUTTON_SIZE.SM} iconLeft={ICON_NAME.HELP} iconRight={null} ariaHasPopup={ARIA_HAS_POPUP.DIALOG} onClick={vi.fn()} />
    );
    expect(screen.getByRole('button', {name: 'Help'}).getAttribute('aria-haspopup')).toBe(ARIA_HAS_POPUP.DIALOG);
  });

  it('cannot submit a form it sits in', async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn((event: FormEvent) => event.preventDefault());
    render(
      <form onSubmit={onSubmit}>
        <Button label="Get Started" onClick={vi.fn()} />
      </form>
    );
    await user.click(screen.getByRole('button', {name: 'Get Started'}));
    expect(onSubmit).not.toHaveBeenCalled();
  });
});
