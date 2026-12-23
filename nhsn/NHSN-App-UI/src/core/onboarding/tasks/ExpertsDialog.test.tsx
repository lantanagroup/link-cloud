import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, describe, expect, it, vi} from 'vitest';
import bundledCommon from '../../localization/bundled/common.json';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {ExpertsDialog} from './ExpertsDialog';

describe('ExpertsDialog', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  it('renders nothing while closed', () => {
    render(<ExpertsDialog open={false} onClose={vi.fn()} />);

    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('names each kind of expert and the work they help with', () => {
    render(<ExpertsDialog open onClose={vi.fn()} />);

    expect(screen.getByRole('dialog', {name: 'How to identify and work with your experts'})).toBeTruthy();
    expect(screen.getByText('IT/EHR technical staff')).toBeTruthy();
    expect(screen.getByText('EHR mapping analyst')).toBeTruthy();
    expect(screen.getByText('Clinical or data quality analyst')).toBeTruthy();
  });

  it('closes on Got it', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    render(<ExpertsDialog open onClose={onClose} />);

    await user.click(screen.getByRole('button', {name: 'Got it'}));

    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it('opens Help from More in Help', async () => {
    const user = userEvent.setup();
    const onMoreInHelp = vi.fn();
    render(<ExpertsDialog open onClose={vi.fn()} onMoreInHelp={onMoreInHelp} />);

    await user.click(screen.getByRole('button', {name: 'More in Help'}));

    expect(onMoreInHelp).toHaveBeenCalledTimes(1);
  });
});
