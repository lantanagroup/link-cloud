import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen, waitFor, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {MOCK_HSLOC_CODES} from '../../../../shell/mocks/hslocCodes';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {HslocTaskRow} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {ROUTE_ID} from '../../../routing/constants';
import {HSLOC_TASK, INVALID_FIELD_SELECTOR, MAPPING_TABLE_PAGE_SIZE} from '../../../shared/appConstants';
import {TaskFooterHost, TaskFooterProvider} from '../../TaskFooterHost';
import {HSLOC_PICKER_PAGE_SIZE, HSLOC_REFERENCE_PAGE_SIZE} from './constants';
import {HslocStep} from './HslocStep';

const stub = vi.hoisted(() => ({navigate: vi.fn(), leaveGuard: vi.fn()}));

vi.mock('../../../routing/RouterProvider', () => ({
  useRouter: () => ({navigate: stub.navigate}),
  useLeaveGuard: stub.leaveGuard
}));

function mapping(n: number): HslocTaskRow {
  return {
    sourceCode: `W${n}`,
    identifierSystem: `https://example.test/loc/${n}`,
    identifierValue: `LOC-${n}`,
    hslocCode: '1060-3'
  };
}

function renderStep(mappings: HslocTaskRow[] = [], client = new MockApiClient(), rowVersion: string | null = null) {
  render(
    <QueryClientProvider client={new QueryClient({defaultOptions: {queries: {retry: false}}})}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <TaskFooterProvider>
            <HslocStep
              facilityId="FAC-1"
              task={{
                key: HSLOC_TASK,
                status: 'InProgress',
                rowVersion,
                values: {mappings},
                evidence: {}
              }}
              onSaved={vi.fn()}
            />
            <TaskFooterHost />
          </TaskFooterProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
  return client;
}

describe('HslocStep', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  beforeEach(() => {
    stub.navigate.mockClear();
    window.sessionStorage.clear();
  });

  it('records complete mappings Normalization already holds when the task was never saved', async () => {
    const client = new MockApiClient();
    const save = vi.spyOn(client, 'saveOnboardingTask');
    renderStep([mapping(1)], client);

    await waitFor(() => expect(save).toHaveBeenCalledTimes(1));
    expect(save.mock.calls[0]?.[0]).toBe(HSLOC_TASK);
    expect(save.mock.calls[0]?.[1]).toEqual({mappings: [mapping(1)]});
  });

  it('sends nothing on open for a task that was saved before, or whose mappings are incomplete', async () => {
    const saved = new MockApiClient();
    const savedSpy = vi.spyOn(saved, 'saveOnboardingTask');
    renderStep([mapping(1)], saved, 'v1');
    const incomplete = new MockApiClient();
    const incompleteSpy = vi.spyOn(incomplete, 'saveOnboardingTask');
    renderStep([{...mapping(2), hslocCode: ''}], incomplete);

    await new Promise(resolve => setTimeout(resolve, 50));
    expect(savedSpy).not.toHaveBeenCalled();
    expect(incompleteSpy).not.toHaveBeenCalled();
  });

  it('shows the saved mappings with a labelled field per cell', () => {
    renderStep([mapping(1)]);

    expect(screen.getByRole('heading', {name: 'HSLOC Code Mappings'})).toBeTruthy();
    expect(
      (
        screen.getByRole('textbox', {
          name: 'Your (local) Code, mapping 1'
        }) as HTMLInputElement
      ).value
    ).toBe('W1');
    expect(
      (
        screen.getByRole('textbox', {
          name: 'Location.identifier system, mapping 1'
        }) as HTMLInputElement
      ).value
    ).toBe('https://example.test/loc/1');
    expect(
      (
        screen.getByRole('textbox', {
          name: 'Location.identifier value, mapping 1'
        }) as HTMLInputElement
      ).value
    ).toBe('LOC-1');
  });

  it('heads the table with the worksheet columns and Remove', () => {
    renderStep([mapping(1)]);
    const headers = screen.getAllByRole('columnheader').map(header => header.textContent?.trim());
    expect(headers).toEqual(['Your (local) Code', 'Location.identifier system', 'Location.identifier value', 'HSLOC Code', 'Remove']);
  });

  it('pages the mappings with the design pager and adds a row on the last page', async () => {
    const user = userEvent.setup();
    renderStep(Array.from({length: MAPPING_TABLE_PAGE_SIZE + 2}, (_, index) => mapping(index + 1)));

    const pager = screen.getByRole('navigation', {
      name: 'HSLOC mapping pages'
    });
    expect(within(pager).getByText(`1–${MAPPING_TABLE_PAGE_SIZE} of ${MAPPING_TABLE_PAGE_SIZE + 2}`)).toBeTruthy();
    expect(within(pager).getByRole('button', {name: 'Page 1'}).getAttribute('aria-current')).toBe('page');

    await user.click(within(pager).getByRole('button', {name: 'Page 2'}));
    expect(
      (
        screen.getByRole('textbox', {
          name: `Your (local) Code, mapping ${MAPPING_TABLE_PAGE_SIZE + 1}`
        }) as HTMLInputElement
      ).value
    ).toBe(`W${MAPPING_TABLE_PAGE_SIZE + 1}`);
    expect(screen.queryByRole('textbox', {name: 'Your (local) Code, mapping 1'})).toBeNull();

    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));
    expect(
      (
        screen.getByRole('textbox', {
          name: `Your (local) Code, mapping ${MAPPING_TABLE_PAGE_SIZE + 3}`
        }) as HTMLInputElement
      ).value
    ).toBe('');
  });

  it('starts an empty task with no rows, and Add Mapping adds the first', async () => {
    const user = userEvent.setup();
    renderStep([]);

    expect(screen.queryByRole('textbox', {name: 'Your (local) Code, mapping 1'})).toBeNull();
    expect(screen.getByText('No mappings yet. Select Add Mapping to start.')).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));
    await user.type(screen.getByRole('textbox', {name: 'Your (local) Code, mapping 1'}), '3W');

    expect((screen.getByRole('button', {name: 'Remove mapping 1 (3W)'}) as HTMLButtonElement).disabled).toBe(false);
  });

  it('removes the only mapping', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1)]);

    await user.click(screen.getByRole('button', {name: 'Remove mapping 1 (W1)'}));

    expect(screen.queryByRole('textbox', {name: 'Your (local) Code, mapping 1'})).toBeNull();
  });

  it('on Next with no mappings, moves on to Map Encounter Codes with the task left unfinished', async () => {
    const user = userEvent.setup();
    renderStep([]);

    await user.click(screen.getByRole('button', {name: 'Next: Map Encounter Codes'}));

    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.ENCOUNTER}}));
  });

  it('with no mappings, Show me says one is needed to complete the task', async () => {
    const user = userEvent.setup();
    renderStep([]);

    await user.click(screen.getByRole('button', {name: 'Show me'}));

    expect(await screen.findByText('Add at least one mapping to complete this task.')).toBeTruthy();
    expect(stub.navigate).not.toHaveBeenCalled();
  });

  it('goes back to the server task with no mappings', async () => {
    const user = userEvent.setup();
    renderStep([]);

    await user.click(screen.getByRole('button', {name: 'Previous'}));

    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.SERVER}}));
  });

  it('on Next, focuses the first problem', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1), {sourceCode: 'W2'}, {}]);

    await user.click(screen.getByRole('button', {name: 'Next: Map Encounter Codes'}));

    await waitFor(() => expect(document.activeElement?.closest(INVALID_FIELD_SELECTOR)).not.toBeNull());
    expect(stub.navigate).not.toHaveBeenCalled();
  });

  it('says what each row is missing, and shows nothing on a row added after Next', async () => {
    const user = userEvent.setup();
    renderStep([{sourceCode: 'W1'}, {hslocCode: MOCK_HSLOC_CODES[0].code}]);

    await user.click(screen.getByRole('button', {name: 'Next: Map Encounter Codes'}));
    expect(await screen.findByText('Choose an HSLOC code.')).toBeTruthy();
    expect(screen.getByText('Enter a local code.')).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));

    expect(screen.getAllByText('Enter a local code.')).toHaveLength(1);
    expect(screen.getAllByText('Choose an HSLOC code.')).toHaveLength(1);
  });

  it('shows no errors on the blank row left after a remove, until Next', async () => {
    const user = userEvent.setup();
    renderStep([{sourceCode: 'W1'}, {}]);

    await user.click(screen.getByRole('button', {name: 'Next: Map Encounter Codes'}));
    expect(await screen.findAllByText('Choose an HSLOC code.')).toHaveLength(2);

    await user.click(screen.getByRole('button', {name: 'Remove mapping 1 (W1)'}));

    expect(screen.queryByText('Choose an HSLOC code.')).toBeNull();
    expect(screen.queryByText('Enter a local code.')).toBeNull();
  });

  it('offers undo after a remove', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1), mapping(2)]);

    await user.click(screen.getByRole('button', {name: 'Remove mapping 1 (W1)'}));
    await user.click(await screen.findByRole('button', {name: 'Undo'}));

    expect((screen.getByRole('textbox', {name: 'Your (local) Code, mapping 1'}) as HTMLInputElement).value).toBe('W1');
  });

  it('removes a row', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1), mapping(2)]);

    await user.click(screen.getByRole('button', {name: 'Remove mapping 1 (W1)'}));

    expect(
      (
        screen.getByRole('textbox', {
          name: 'Your (local) Code, mapping 1'
        }) as HTMLInputElement
      ).value
    ).toBe('W2');
    expect(screen.queryByRole('textbox', {name: 'Your (local) Code, mapping 2'})).toBeNull();
  });

  it('goes back to the server task from the footer', async () => {
    const user = userEvent.setup();
    renderStep();

    await user.click(screen.getByRole('button', {name: 'Previous'}));

    await waitFor(() =>
      expect(stub.navigate).toHaveBeenCalledWith({
        to: {id: ROUTE_ID.SERVER}
      })
    );
  });

  it('asks the server for for picker codes 50 at a time', async () => {
    const client = new MockApiClient();
    const page = vi.spyOn(client, 'getHslocCodesPage');
    renderStep([mapping(1)], client);

    await waitFor(() => expect(page).toHaveBeenCalledWith({page: 1, pageSize: HSLOC_PICKER_PAGE_SIZE, search: undefined}));
  });

  describe('HSLOC Reference Table', () => {
    it('opens from the section header and pages the codes on the server', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      const page = vi.spyOn(client, 'getHslocCodesPage');
      renderStep([mapping(1)], client);

      await user.click(screen.getByRole('button', {name: 'View HSLOC Reference Table'}));
      const dialog = await screen.findByRole('dialog', {
        name: 'HSLOC reference'
      });

      expect(await within(dialog).findByText(`${MOCK_HSLOC_CODES.length} HSLOC codes`)).toBeTruthy();
      const pager = within(dialog).getByRole('navigation', {
        name: 'HSLOC reference pages'
      });
      await user.click(within(pager).getByRole('button', {name: 'Page 2'}));

      await waitFor(() =>
        expect(page).toHaveBeenLastCalledWith({
          page: 2,
          pageSize: HSLOC_REFERENCE_PAGE_SIZE,
          search: undefined
        })
      );
      expect(within(pager).getByRole('button', {name: 'Page 2'}).getAttribute('aria-current')).toBe('page');
    });

    it('searches from the first page and bolds codes already mapped', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      const page = vi.spyOn(client, 'getHslocCodesPage');
      renderStep([mapping(1)], client);

      await user.click(screen.getByRole('button', {name: 'View HSLOC Reference Table'}));
      const dialog = await screen.findByRole('dialog', {
        name: 'HSLOC reference'
      });
      await user.type(within(dialog).getByRole('textbox', {name: 'Search codes'}), '1060-3');

      await waitFor(() =>
        expect(page).toHaveBeenLastCalledWith({
          page: 1,
          pageSize: HSLOC_REFERENCE_PAGE_SIZE,
          search: '1060-3'
        })
      );
      const code = await within(dialog).findByText('1060-3');
      expect(code.tagName).toBe('STRONG');
    });

    it('shows the description, CDC label and the local codes mapped to each code', async () => {
      const user = userEvent.setup();
      renderStep([mapping(1), mapping(2)]);

      await user.click(screen.getByRole('button', {name: 'View HSLOC Reference Table'}));
      const dialog = await screen.findByRole('dialog', {name: 'HSLOC reference'});
      await user.type(within(dialog).getByRole('textbox', {name: 'Search codes'}), '1060-3');

      const headers = within(dialog)
        .getAllByRole('columnheader')
        .map(header => header.textContent?.trim());
      expect(headers).toEqual(['Code', 'Description', 'CDC label', 'Mapped from']);
      expect(await within(dialog).findByText('W1, W2')).toBeTruthy();
    });

    it('does not load codes while closed', () => {
      const client = new MockApiClient();
      const page = vi.spyOn(client, 'getHslocCodesPage');
      renderStep([], client);

      expect(page).not.toHaveBeenCalledWith(expect.objectContaining({pageSize: HSLOC_REFERENCE_PAGE_SIZE}));
    });
  });
});
