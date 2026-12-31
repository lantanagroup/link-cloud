import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, describe, expect, it, vi} from 'vitest';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {AUTOSAVE_STATUS} from './constants';
import {TaskStuckAlert} from './TaskStuckAlert';

describe('TaskStuckAlert', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  it('says nothing was saved and reloads on a conflict', async () => {
    const onReload = vi.fn();
    render(<TaskStuckAlert kind={AUTOSAVE_STATUS.conflict} onReload={onReload} />);

    expect(screen.getByText(/Your change was not saved\./)).toBeTruthy();
    await userEvent.setup().click(screen.getByRole('button', {name: 'Reload task'}));

    expect(onReload).toHaveBeenCalledOnce();
  });

  it('offers no reload when saving is blocked', () => {
    render(<TaskStuckAlert kind={AUTOSAVE_STATUS.blocked} onReload={vi.fn()} />);

    expect(screen.getByRole('alert')).toBeTruthy();
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('shows nothing while saving works', () => {
    render(<TaskStuckAlert kind={AUTOSAVE_STATUS.saved} onReload={vi.fn()} />);

    expect(screen.queryByRole('alert')).toBeNull();
  });
});
