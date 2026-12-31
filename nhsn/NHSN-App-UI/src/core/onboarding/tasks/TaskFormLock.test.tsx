import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, describe, expect, it, vi} from 'vitest';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {AUTOSAVE_STATUS} from './constants';
import {TaskFormLock} from './TaskFormLock';
import {TaskStuckAlert} from './TaskStuckAlert';

const HINT = 'Reload the task to continue editing.';

function view(locked: boolean) {
  return (
    <div>
      <TaskStuckAlert kind={locked ? AUTOSAVE_STATUS.conflict : AUTOSAVE_STATUS.saved} onReload={vi.fn()} />
      <TaskFormLock locked={locked}>
        <span>form</span>
      </TaskFormLock>
    </div>
  );
}

describe('TaskFormLock', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  it('makes the form inert, says why, and sends a click to the conflict alert', async () => {
    render(view(true));
    const alert = screen.getByRole('alert').closest<HTMLElement>('[data-task-stuck]');
    expect(document.activeElement).toBe(alert);
    (document.activeElement as HTMLElement).blur();
    expect(screen.getByText('form').closest('[inert]')).toBeTruthy();

    await userEvent.setup().click(screen.getByTitle(HINT));

    expect(document.activeElement).toBe(alert);
  });

  it('leaves the form alone while saving works', () => {
    render(view(false));

    expect(screen.getByText('form').closest('[inert]')).toBeNull();
    expect(screen.queryByTitle(HINT)).toBeNull();
  });
});
