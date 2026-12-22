import {fireEvent, render, screen} from '@testing-library/react';
import {describe, expect, it, vi} from 'vitest';
import {Toast} from './Toast';

describe('Toast', () => {
  it('is a polite status', () => {
    render(<Toast message="Saved." />);
    expect(screen.getByRole('status').textContent).toContain('Saved.');
  });

  it('runs its action and closes from a named button', () => {
    const onAction = vi.fn();
    const onClose = vi.fn();
    render(<Toast message="Row removed." actionLabel="Undo" onAction={onAction} onClose={onClose} dismissLabel="Dismiss" />);

    fireEvent.click(screen.getByRole('button', {name: 'Undo'}));
    fireEvent.click(screen.getByRole('button', {name: 'Dismiss'}));
    expect(onAction).toHaveBeenCalledTimes(1);
    expect(onClose).toHaveBeenCalledTimes(1);
  });
});
