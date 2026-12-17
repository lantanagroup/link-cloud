import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {Accordion} from './Accordion';

const ITEMS = [
  {
    title: 'Map Location Codes (HSLOC)',
    content: <p>Map each care area to a CDC location code.</p>,
    action: {label: 'Go to Map Location Codes (HSLOC)', onClick: vi.fn()}
  },
  {title: 'Map Encounter Codes', content: <p>Map encounter types.</p>}
];

describe('Accordion', () => {
  it('starts with every row closed', () => {
    const {container} = render(<Accordion items={ITEMS} />);
    expect(container.querySelectorAll('details[open]')).toHaveLength(0);
  });

  // Enter and Space on a summary are native browser behaviour that jsdom does not reproduce.
  it('opens and closes a row from its heading', async () => {
    const user = userEvent.setup();
    const {container} = render(<Accordion items={ITEMS} />);
    const [first, second] = Array.from(container.querySelectorAll('details'));

    await user.click(screen.getByText('Map Location Codes (HSLOC)'));
    expect(first.open).toBe(true);

    expect(second.open).toBe(false);

    await user.click(screen.getByText('Map Location Codes (HSLOC)'));
    expect(first.open).toBe(false);
  });

  it('runs the row action', async () => {
    const user = userEvent.setup();
    render(<Accordion items={ITEMS} />);
    await user.click(screen.getByText('Map Location Codes (HSLOC)'));

    await user.click(screen.getByRole('button', {name: 'Go to Map Location Codes (HSLOC)'}));
    expect(ITEMS[0].action?.onClick).toHaveBeenCalledTimes(1);
  });
});
