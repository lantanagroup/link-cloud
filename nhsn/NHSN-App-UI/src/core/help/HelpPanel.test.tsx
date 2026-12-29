import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../api/ApiClientContext';
import bundledCommon from '../localization/bundled/common.json';
import bundledOnboarding from '../localization/bundled/onboarding.json';
import {NotificationProvider} from '../notifications/NotificationProvider';
import {HelpButton, HelpProvider} from './index';

vi.mock('../routing/RouterProvider', () => ({useRouter: () => ({route: {id: 'dashboard'}, navigate: vi.fn()})}));

function renderPanel(onSubmitTicket?: Parameters<typeof HelpProvider>[0]['onSubmitTicket']) {
  const client = new QueryClient({defaultOptions: {queries: {retry: false}}});
  return render(
    <QueryClientProvider client={client}>
      <ApiClientProvider client={new MockApiClient()}>
        <NotificationProvider>
          <HelpProvider onSubmitTicket={onSubmitTicket}>
            <HelpButton />
          </HelpProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
}

beforeAll(() => {
  i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
});

describe('Help panel', () => {
  it('opens at the FAQs and closes again', async () => {
    const user = userEvent.setup();
    renderPanel();
    expect(screen.queryByRole('dialog')).toBeNull();

    await user.click(screen.getByRole('button', {name: 'Help'}));
    const [dialog] = screen.getAllByRole('dialog', {name: 'Help'});
    expect(within(dialog).getByRole('tab', {name: 'FAQs', selected: true})).toBeTruthy();
    expect(within(dialog).getByRole('heading', {name: 'Guidance for all of onboarding'})).toBeTruthy();

    await user.click(within(dialog).getByRole('button', {name: 'Close'}));
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('lists the glossary terms with their definitions', async () => {
    const user = userEvent.setup();
    renderPanel();
    await user.click(screen.getByRole('button', {name: 'Help'}));

    expect(screen.getByRole('heading', {name: 'Glossary'})).toBeTruthy();
    expect(screen.getByText('Encounter.type')).toBeTruthy();
    expect(screen.getByText('Medical record number: the patient ID staff search with.')).toBeTruthy();
  });

  it('moves between tabs with the arrow keys', async () => {
    const user = userEvent.setup();
    renderPanel();
    await user.click(screen.getByRole('button', {name: 'Help'}));

    screen.getByRole('tab', {name: 'FAQs'}).focus();
    await user.keyboard('{ArrowRight}');
    expect(screen.getByRole('tab', {name: 'Worksheets and instructions', selected: true})).toBeTruthy();
    await user.keyboard('{ArrowRight}');
    expect(screen.getByRole('tab', {name: 'Your experts', selected: true})).toBeTruthy();
    expect(screen.getByRole('heading', {name: 'How to identify and work with your experts'})).toBeTruthy();
    await user.keyboard('{ArrowRight}');
    expect(screen.getByRole('tab', {name: 'FAQs', selected: true})).toBeTruthy();
    await user.keyboard('{End}');
    expect(screen.getByRole('tab', {name: 'Your experts', selected: true})).toBeTruthy();
  });

  it('opens the ticket form from Still need help and goes back', async () => {
    const user = userEvent.setup();
    renderPanel();
    await user.click(screen.getByRole('button', {name: 'Help'}));
    await user.click(screen.getByRole('button', {name: 'Create a ServiceNow Support Ticket'}));

    expect(screen.getByRole('heading', {name: 'Create a ServiceNow Support Ticket'})).toBeTruthy();
    expect(screen.getByRole('tab', {name: 'FAQs', selected: true})).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Back to FAQs'}));
    expect(screen.getByRole('tab', {name: 'FAQs', selected: true})).toBeTruthy();
  });

  it('keeps Submit disabled, and says why, while no ticket service is connected', async () => {
    const user = userEvent.setup();
    renderPanel();
    await user.click(screen.getByRole('button', {name: 'Help'}));
    await user.click(screen.getByRole('button', {name: 'Create a ServiceNow Support Ticket'}));

    const submit = screen.getByRole('button', {name: 'Submit Ticket'});
    expect(submit.hasAttribute('disabled') || submit.getAttribute('aria-disabled') === 'true').toBe(true);
    expect(screen.getByText('Ticket submission is not connected yet.')).toBeTruthy();
  });

  it('shows field errors on a submit attempt and does not send an incomplete ticket', async () => {
    const user = userEvent.setup();
    const sent: unknown[] = [];
    renderPanel(async values => {
      sent.push(values);
      return {number: 'INC1'};
    });
    await user.click(screen.getByRole('button', {name: 'Help'}));
    await user.click(screen.getByRole('button', {name: 'Create a ServiceNow Support Ticket'}));
    await user.click(screen.getByRole('button', {name: 'Submit Ticket'}));

    expect(await screen.findByText('Enter a subject.')).toBeTruthy();
    expect(screen.getByText('Describe the issue.')).toBeTruthy();
    expect(sent).toHaveLength(0);
  });

  it('keeps the ticket draft across tab changes and closing the panel', async () => {
    const user = userEvent.setup();
    renderPanel();
    await user.click(screen.getByRole('button', {name: 'Help'}));
    await user.click(screen.getByRole('button', {name: 'Create a ServiceNow Support Ticket'}));
    await user.type(screen.getByRole('textbox', {name: /Subject/}), 'Census is empty');
    await user.type(screen.getByRole('textbox', {name: /Description/}), 'No patients since Monday.');

    await user.click(screen.getByRole('tab', {name: 'FAQs'}));
    await user.click(screen.getByRole('button', {name: 'Close'}));
    await user.click(screen.getByRole('button', {name: 'Help'}));
    await user.click(screen.getByRole('button', {name: 'Create a ServiceNow Support Ticket'}));

    expect(screen.getByDisplayValue('Census is empty')).toBeTruthy();
    expect(screen.getByDisplayValue('No patients since Monday.')).toBeTruthy();
  });

  it('keeps keyboard focus in the dialog when a button replaces the view', async () => {
    const user = userEvent.setup();
    renderPanel(async () => ({number: 'INC1'}));
    await user.click(screen.getByRole('button', {name: 'Help'}));

    screen.getByRole('button', {name: 'Create a ServiceNow Support Ticket'}).focus();
    await user.keyboard('{Enter}');
    expect(document.activeElement).toBe(screen.getByRole('heading', {name: 'Create a ServiceNow Support Ticket'}));

    screen.getByRole('button', {name: 'Back to FAQs'}).focus();
    await user.keyboard('{Enter}');
    expect(document.activeElement).toBe(screen.getByRole('heading', {name: 'Guidance for all of onboarding'}));

    await user.click(screen.getByRole('button', {name: 'Create a ServiceNow Support Ticket'}));
    for (const [field, text] of [
      [/name/i, 'Sam Lee'],
      [/email/i, 'sam@example.com']
    ] as const) {
      await user.clear(screen.getByRole('textbox', {name: field}));
      await user.type(screen.getByRole('textbox', {name: field}), text);
    }
    await user.type(screen.getByRole('textbox', {name: /Subject/}), 'Census is empty');
    await user.type(screen.getByRole('textbox', {name: /Description/}), 'No patients since Monday.');
    await user.click(screen.getByRole('button', {name: 'Submit Ticket'}));

    const another = await screen.findByRole('button', {name: /another/i});
    expect(screen.getByRole('dialog').contains(document.activeElement)).toBe(true);

    await user.click(another);
    expect(document.activeElement).toBe(screen.getByRole('heading', {name: 'Create a ServiceNow Support Ticket'}));
    expect(screen.queryByDisplayValue('Census is empty')).toBeNull();
  });
});
