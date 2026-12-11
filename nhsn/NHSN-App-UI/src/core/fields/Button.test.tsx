import React from 'react';
import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {beforeEach, describe, expect, it, vi} from 'vitest';
import {ensureI18nInitialized} from '../localization/i18n';
import {Button} from './layout';

/**
 * The shared button's blocked states. A blocked button used to be styled and nothing else, so it
 * reported itself enabled and a press on it silently did nothing (LEGLINK-1765).
 */
describe('Button', () => {
  beforeEach(async () => {
    await ensureI18nInitialized();
  });

  const theButton = () => screen.getByRole('button', {name: /Go/}) as HTMLButtonElement;

  it('is an ordinary button when it is neither disabled nor loading', async () => {
    const onClick = vi.fn();
    render(<Button onClick={onClick}>Go</Button>);

    expect(theButton().disabled).toBe(false);
    expect(theButton().hasAttribute('aria-disabled')).toBe(false);
    expect(theButton().className).not.toContain('nhsn-link__button--disabled');

    await userEvent.click(theButton());
    expect(onClick).toHaveBeenCalledTimes(1);
  });

  it('is really disabled when disabled: not pressable, and not in the tab order', async () => {
    const onClick = vi.fn();
    render(
      <>
        <Button onClick={onClick} disabled>
          Go
        </Button>
        <button type="button">after</button>
      </>
    );

    expect(theButton().disabled).toBe(true);
    // Still styled as before, so nothing about its look depends on this change.
    expect(theButton().className).toContain('nhsn-link__button--disabled');

    await userEvent.click(theButton());
    expect(onClick).not.toHaveBeenCalled();

    await userEvent.tab();
    expect(document.activeElement).toBe(screen.getByRole('button', {name: 'after'}));
  });

  it('says it is unavailable while loading, but keeps the focus it was holding', async () => {
    const onClick = vi.fn();
    const {rerender} = render(<Button onClick={onClick}>Go</Button>);
    theButton().focus();

    rerender(
      <Button onClick={onClick} loading>
        Go
      </Button>
    );

    expect(theButton().disabled).toBe(false);
    expect(theButton().getAttribute('aria-disabled')).toBe('true');
    expect(document.activeElement).toBe(theButton());
    expect(screen.getByRole('status')).toBeTruthy();

    await userEvent.click(theButton());
    await userEvent.keyboard('{Enter}');
    expect(onClick).not.toHaveBeenCalled();
  });

  it('treats a button that is both disabled and loading as loading', async () => {
    // The footer buttons pass \`disabled={saving}\` and \`loading\` together for the one just pressed.
    const onClick = vi.fn();
    render(
      <Button onClick={onClick} disabled loading>
        Go
      </Button>
    );

    expect(theButton().disabled).toBe(false);
    expect(theButton().getAttribute('aria-disabled')).toBe('true');

    await userEvent.click(theButton());
    expect(onClick).not.toHaveBeenCalled();
  });

  it('does not submit the form it sits in while loading', async () => {
    const onSubmit = vi.fn((event: React.FormEvent) => event.preventDefault());
    render(
      <form onSubmit={onSubmit}>
        <Button type="submit" loading>
          Go
        </Button>
      </form>
    );

    await userEvent.click(theButton());

    expect(onSubmit).not.toHaveBeenCalled();
  });
});
