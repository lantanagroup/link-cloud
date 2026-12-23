import type {FormEvent} from 'react';
import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {Button} from './Button';
import {BUTTON_KIND, ICON_NAME} from '../shared/appConstants';

describe('Button', () => {
  it('is named by its label alone, with its icons hidden', () => {
    render(<Button label="Get Started" iconLeft={ICON_NAME.INFO} onClick={vi.fn()} />);
    expect(screen.getByRole('button', {name: 'Get Started'})).toBeTruthy();
  });

  it('a text button can carry a fuller name than its visible text', () => {
    render(<Button label="Summary" ariaLabel="Configuration summary" iconRight={null} onClick={vi.fn()} />);
    expect(screen.getByRole('button', {name: 'Configuration summary'}).textContent).toBe('Summary');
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

  it('an icon button is named by its label and passes on its state', async () => {
    const user = userEvent.setup();
    const onClick = vi.fn();
    render(<Button kind={BUTTON_KIND.ICON} icon={ICON_NAME.CLOSE} label="Dismiss" ariaExpanded={false} onClick={onClick} />);
    const button = screen.getByRole('button', {name: 'Dismiss'});
    expect(button.textContent).toBe('');
    expect(button.getAttribute('aria-expanded')).toBe('false');
    await user.click(button);
    expect(onClick).toHaveBeenCalledTimes(1);
  });

  it('a task button selects when available and is focusable but inert when locked', async () => {
    const user = userEvent.setup();
    const onClick = vi.fn();
    const {rerender} = render(<Button kind={BUTTON_KIND.TASK} className="x" label="Facility" current unavailable={false} onClick={onClick} />);
    const button = screen.getByRole('button', {name: 'Facility'});
    await user.click(button);
    expect(onClick).toHaveBeenCalledTimes(1);
    expect(button.getAttribute('aria-current')).toBe('page');

    rerender(<Button kind={BUTTON_KIND.TASK} className="x" label="Facility" unavailable onClick={onClick} />);
    await user.click(screen.getByRole('button', {name: 'Facility'}));
    expect(onClick).toHaveBeenCalledTimes(1);
    expect(screen.getByRole('button', {name: 'Facility'}).getAttribute('aria-disabled')).toBe('true');
    expect(screen.getByRole('button', {name: 'Facility'}).hasAttribute('disabled')).toBe(false);
  });

  it('a locked task button runs onUnavailableClick instead of onClick, and can carry a fuller name', async () => {
    const user = userEvent.setup();
    const onClick = vi.fn();
    const onUnavailableClick = vi.fn();
    render(
      <Button
        kind={BUTTON_KIND.TASK}
        className="x"
        label="Facility"
        ariaLabel="Facility, Locked"
        unavailable
        onUnavailableClick={onUnavailableClick}
        onClick={onClick}
      />
    );
    await user.click(screen.getByRole('button', {name: 'Facility, Locked'}));
    expect(onUnavailableClick).toHaveBeenCalledTimes(1);
    expect(onClick).not.toHaveBeenCalled();
  });

  it('does not run onClick while disabled', async () => {
    const user = userEvent.setup();
    const onClick = vi.fn();
    render(<Button kind={BUTTON_KIND.ICON} icon={ICON_NAME.PLUS} label="Increase" disabled onClick={onClick} />);
    await user.click(screen.getByRole('button', {name: 'Increase'}));
    expect(onClick).not.toHaveBeenCalled();
  });
});
