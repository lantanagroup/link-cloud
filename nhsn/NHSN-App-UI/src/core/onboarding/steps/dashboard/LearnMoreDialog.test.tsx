import {render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, describe, expect, it, vi} from 'vitest';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {LEARN_TOPIC} from './constants';
import {LearnMoreDialog} from './LearnMoreDialog';

describe('LearnMoreDialog', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  it('renders nothing without a topic', () => {
    render(<LearnMoreDialog topic={null} onClose={vi.fn()} onMoreHelp={vi.fn()} />);

    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('explains the experts, naming each one with its role', () => {
    render(<LearnMoreDialog topic={LEARN_TOPIC.EXPERTS} onClose={vi.fn()} onMoreHelp={vi.fn()} />);

    const dialog = screen.getByRole('dialog', {name: 'How to identify and work with your experts'});
    const experts = within(dialog).getAllByRole('listitem');
    expect(experts).toHaveLength(3);
    expect(within(experts[0]).getByText('IT/EHR technical staff')).toBeTruthy();
    expect(within(dialog).getByText(/^Send each person the worksheet/)).toBeTruthy();
  });

  it('explains the worksheets in three paragraphs with no expert list', () => {
    render(<LearnMoreDialog topic={LEARN_TOPIC.WORKSHEETS} onClose={vi.fn()} onMoreHelp={vi.fn()} />);

    const dialog = screen.getByRole('dialog', {name: 'Sharing and Uploading Worksheets'});
    expect(within(dialog).queryByRole('list')).toBeNull();
    expect(within(dialog).getByText(/^There is one workbook/)).toBeTruthy();
    expect(within(dialog).getByText(/^Nothing is applied until you review it/)).toBeTruthy();
  });

  it('closes with Got it, Close or Escape, and goes on to Help with More in Help', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    const onMoreHelp = vi.fn();
    render(<LearnMoreDialog topic={LEARN_TOPIC.WORKSHEETS} onClose={onClose} onMoreHelp={onMoreHelp} />);

    await user.click(screen.getByRole('button', {name: 'Got it'}));
    await user.click(screen.getByRole('button', {name: 'Close'}));
    await user.keyboard('{Escape}');
    expect(onClose).toHaveBeenCalledTimes(3);

    await user.click(screen.getByRole('button', {name: 'More in Help'}));
    expect(onMoreHelp).toHaveBeenCalledTimes(1);
  });
});
