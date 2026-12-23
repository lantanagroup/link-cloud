import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, describe, expect, it, vi} from 'vitest';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {EditingBanner} from './EditingBanner';

const DEPENDENTS = ['Hsloc', 'Encounter'] as const;

describe('EditingBanner', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  it('counts what is left and lists each task the changes lock', () => {
    render(<EditingBanner remaining={2} complete={false} dependents={DEPENDENTS} onUndo={vi.fn()} />);

    expect(
      screen.getByText('With these changes this task isn’t complete (2 required items left). These tasks are locked until it is:')
    ).toBeTruthy();
    expect(screen.getAllByText('Blocked')).toHaveLength(DEPENDENTS.length);
    expect(screen.getByText('Map Encounter Codes')).toBeTruthy();
  });

  it('names the pending action when every value is in', () => {
    render(
      <EditingBanner remaining={0} pendingAction="run the connection test" complete={false} dependents={DEPENDENTS} onUndo={vi.fn()} />
    );

    expect(
      screen.getByText('With these changes this task isn’t complete (run the connection test). These tasks are locked until it is:')
    ).toBeTruthy();
  });

  it('locks nothing once the task is complete again', () => {
    render(<EditingBanner remaining={0} complete dependents={DEPENDENTS} onUndo={vi.fn()} />);

    expect(screen.getByText('No other task is affected.')).toBeTruthy();
    expect(screen.queryByText('Blocked')).toBeNull();
  });

  it('undoes the changes', async () => {
    const user = userEvent.setup();
    const onUndo = vi.fn();
    render(<EditingBanner remaining={1} complete={false} dependents={DEPENDENTS} onUndo={onUndo} />);

    await user.click(screen.getByRole('button', {name: 'Undo my changes'}));

    expect(onUndo).toHaveBeenCalledTimes(1);
  });
});
