import {render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {ROUTE_ID} from '../../../routing/constants';
import {WelcomeStep} from './WelcomeStep';

const stub = vi.hoisted(() => ({navigate: vi.fn()}));

vi.mock('../../../routing/RouterProvider', () => ({useRouter: () => ({navigate: stub.navigate})}));

describe('WelcomeStep', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  beforeEach(() => {
    stub.navigate.mockClear();
  });

  it('renders the title and the three expert kinds', () => {
    render(<WelcomeStep />);

    expect(screen.getByRole('heading', {level: 1, name: 'Welcome to dQM Onboarding via NHSNLink'})).toBeTruthy();
    expect(screen.getByText('Needs EHR Mapping Analyst')).toBeTruthy();
    expect(screen.getByText('Needs IT/EHR technical staff')).toBeTruthy();
    expect(screen.getByText('Needs Clinical or Data Quality Analyst')).toBeTruthy();
  });

  it('goes to the dashboard from Get Started', async () => {
    render(<WelcomeStep />);

    await userEvent.setup().click(screen.getByRole('button', {name: 'Get Started'}));

    expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.DASHBOARD}});
  });

  it('opens the help dialog from Help and from a Learn more link, and closes it with Close or Escape', async () => {
    const user = userEvent.setup();
    render(<WelcomeStep />);
    const isOpen = () => screen.queryByRole('dialog') !== null;

    expect(isOpen()).toBe(false);
    await user.click(screen.getByRole('button', {name: 'Help'}));
    expect(isOpen()).toBe(true);

    await user.click(screen.getByRole('button', {name: 'Close'}));
    expect(isOpen()).toBe(false);

    await user.click(screen.getByRole('button', {name: 'Help'}));
    await user.keyboard('{Escape}');
    expect(isOpen()).toBe(false);

    await user.click(screen.getByRole('button', {name: 'Learn more: Identify your experts'}));
    expect(isOpen()).toBe(true);
  });
});
