import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it} from 'vitest';
import {Tooltip} from './Tooltip';

function bubble() {
  return screen.getByText('Sets when each reporting day ends.', {selector: '[role="tooltip"]'}) as HTMLElement;
}

describe('Tooltip', () => {
  it('describes its button, and shows on keyboard focus', async () => {
    const user = userEvent.setup();
    render(<Tooltip label="More about Facility time zone" text="Sets when each reporting day ends." />);
    const button = screen.getByRole('button', {name: 'More about Facility time zone'});
    expect(button.getAttribute('aria-describedby')).toBe(bubble().id);
    expect(bubble().hidden).toBe(true);

    await user.tab();
    expect(bubble().hidden).toBe(false);
  });

  it('closes on Escape', async () => {
    const user = userEvent.setup();
    render(<Tooltip label="More about Facility time zone" text="Sets when each reporting day ends." />);
    await user.tab();

    await user.keyboard('{Escape}');
    expect(bubble().hidden).toBe(true);
  });

  it('stays open after a press while the pointer leaves', async () => {
    const user = userEvent.setup();
    render(
      <>
        <Tooltip label="More about Facility time zone" text="Sets when each reporting day ends." />
        <span>elsewhere</span>
      </>
    );
    await user.click(screen.getByRole('button', {name: 'More about Facility time zone'}));
    await user.hover(screen.getByText('elsewhere'));
    expect(bubble().hidden).toBe(false);
  });
});
