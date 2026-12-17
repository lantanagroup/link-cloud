import {useState} from 'react';
import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {Dialog} from './Dialog';
import {DIALOG_PLACEMENT} from '../shared/appConstants';

function Harness({onClose = vi.fn()}: {onClose?: () => void}) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button type="button" onClick={() => setOpen(true)}>
        Help
      </button>
      <Dialog
        open={open}
        title="Help"
        closeLabel="Close"
        placement={DIALOG_PLACEMENT.SIDE}
        footer={<button type="button">Create a ticket</button>}
        onClose={() => {
          onClose();
          setOpen(false);
        }}>
        <button type="button">Go to Facility Details</button>
      </Dialog>
    </>
  );
}

describe('Dialog', () => {
  it('renders nothing while closed', () => {
    render(<Harness />);
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('is a modal dialog named by its title, with focus on the title', async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.click(screen.getByRole('button', {name: 'Help'}));

    const dialog = screen.getByRole('dialog', {name: 'Help'});
    expect(dialog.getAttribute('aria-modal')).toBe('true');
    expect(document.activeElement).toBe(screen.getByRole('heading', {name: 'Help'}));
  });

  it('closes on Escape and returns focus to the button that opened it', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    render(<Harness onClose={onClose} />);
    const opener = screen.getByRole('button', {name: 'Help'});
    await user.click(opener);

    await user.keyboard('{Escape}');
    expect(onClose).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(opener);
  });

  it('closes from its Close button', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    render(<Harness onClose={onClose} />);
    await user.click(screen.getByRole('button', {name: 'Help'}));

    await user.click(screen.getByRole('button', {name: 'Close'}));
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it('keeps Tab inside the dialog', async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.click(screen.getByRole('button', {name: 'Help'}));

    await user.tab();
    expect(document.activeElement).toBe(screen.getByRole('button', {name: 'Close'}));
    await user.tab();
    await user.tab();
    expect(document.activeElement).toBe(screen.getByRole('button', {name: 'Create a ticket'}));
    await user.tab();
    expect(document.activeElement).toBe(screen.getByRole('button', {name: 'Close'}));
    await user.tab({shift: true});
    expect(document.activeElement).toBe(screen.getByRole('button', {name: 'Create a ticket'}));
  });
});
