import {render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import {describe, expect, it, vi} from 'vitest';
import {AppHeader, type AppHeaderLink} from './AppHeader';

const EHR = {label: 'EHR', value: 'Epic', change: {label: 'Change', ariaLabel: 'Change EHR system, currently Epic', onClick: vi.fn()}};

const BACK = {
  navLabel: 'You are here',
  label: 'Onboarding dashboard',
  renderLink: ({className, children}: AppHeaderLink) => (
    <a href="/onboarding" className={className}>
      {children}
    </a>
  )
};

describe('AppHeader', () => {
  it('leads with the facility, and has no navigation landmark, when there is no back link', () => {
    render(<AppHeader facilityName="Riverside Regional" />);
    expect(screen.getByText('Riverside Regional')).toBeTruthy();
    expect(screen.queryByRole('navigation')).toBeNull();
    expect(screen.queryByRole('link')).toBeNull();
  });

  it('on a task page leads with the back link, in its navigation, and moves the facility to the right', () => {
    render(<AppHeader back={BACK} facilityName="Riverside Regional" />);
    const where = screen.getByRole('navigation', {name: 'You are here'});
    expect(within(where).queryByText('Riverside Regional')).toBeNull();
    expect(screen.getByText('Riverside Regional')).toBeTruthy();

    const link = within(where).getByRole('link', {name: 'Onboarding dashboard'});
    expect(link.getAttribute('href')).toBe('/onboarding');
    expect(link.className).toBe('nhsn-link__ds-app-header-back');
  });

  it('names the EHR Change control by the EHR it changes, and runs it', async () => {
    const user = userEvent.setup();
    render(<AppHeader facilityName="Riverside Regional" ehr={EHR} />);
    const change = screen.getByRole('button', {name: 'Change EHR system, currently Epic'});
    expect(change.textContent).toBe('Change');
    expect(screen.getByText('Epic')).toBeTruthy();

    await user.click(change);
    expect(EHR.change.onClick).toHaveBeenCalledTimes(1);
  });

  it('shows the last save and the page tools after the context, in that reading order', () => {
    render(
      <AppHeader
        facilityName="Riverside Regional"
        ehr={EHR}
        savedLabel="Saved 09:44"
        actions={<button type="button">Help</button>}
      />
    );
    const saved = screen.getByText('Saved 09:44');
    const help = screen.getByRole('button', {name: 'Help'});
    expect(screen.getByText('Epic').compareDocumentPosition(saved) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(saved.compareDocumentPosition(help) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('leaves out the EHR and the last save until there is one', () => {
    render(<AppHeader facilityName="Riverside Regional" />);
    expect(screen.queryByRole('button', {name: /Change EHR/})).toBeNull();
    expect(screen.queryByText(/Saved/)).toBeNull();
  });
});
