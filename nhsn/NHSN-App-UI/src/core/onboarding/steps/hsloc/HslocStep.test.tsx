import {QueryClientProvider} from '@tanstack/react-query';
import {cleanup, render, screen, waitFor, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {MOCK_HSLOC_CODES} from '../../../../shell/mocks/hslocCodes';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {HslocTaskRow, OnboardingTaskDetail} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {ROUTE_ID} from '../../../routing/constants';
import {HSLOC_TASK, INVALID_FIELD_SELECTOR, MAPPING_TABLE_PAGE_SIZE} from '../../../shared/appConstants';
import {TaskFooterHost, TaskFooterProvider} from '../../TaskFooterHost';
import {queryClientWithTasks} from '../../taskStatusTestKit';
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

function renderStep(
  mappings: HslocTaskRow[] = [],
  client = new MockApiClient(),
  status: OnboardingTaskDetail<typeof HSLOC_TASK>['status'] = 'InProgress'
) {
  render(
    <QueryClientProvider client={queryClientWithTasks(['Facility', 'Server'])}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <TaskFooterProvider>
            <HslocStep
              facilityId="FAC-1"
              task={{
                key: HSLOC_TASK,
                status,
                rowVersion: null,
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

  it('shows the saved mappings with a labelled field per cell', () => {
    renderStep([mapping(1)]);

    expect(screen.getByRole('heading', {name: 'HSLOC Code Mappings'})).toBeTruthy();
    expect(
      (
        screen.getByRole('textbox', {
          name: 'Your Code, mapping 1'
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
    expect(headers).toEqual(['Your Code', 'Location.identifier system', 'Location.identifier value', 'HSLOC Code', 'Remove']);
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
          name: `Your Code, mapping ${MAPPING_TABLE_PAGE_SIZE + 1}`
        }) as HTMLInputElement
      ).value
    ).toBe(`W${MAPPING_TABLE_PAGE_SIZE + 1}`);
    expect(screen.queryByRole('textbox', {name: 'Your Code, mapping 1'})).toBeNull();

    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));
    expect(
      (
        screen.getByRole('textbox', {
          name: `Your Code, mapping ${MAPPING_TABLE_PAGE_SIZE + 3}`
        }) as HTMLInputElement
      ).value
    ).toBe('');
  });

  it('starts an empty task with no rows, and Add Mapping adds the first', async () => {
    const user = userEvent.setup();
    renderStep([]);

    expect(screen.queryByRole('textbox', {name: 'Your Code, mapping 1'})).toBeNull();
    expect(screen.getByText('No mappings yet. Select Add Mapping to start.')).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));
    await user.type(screen.getByRole('textbox', {name: 'Your Code, mapping 1'}), '3W');

    expect(screen.queryByRole('button', {name: 'Remove mapping 1 (3W)'})).toBeNull();
  });

  it('shows Remove only while there is more than one row', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1)]);

    expect(screen.queryByRole('button', {name: 'Remove mapping 1 (W1)'})).toBeNull();

    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));
    expect(screen.getByRole('button', {name: 'Remove mapping 1 (W1)'})).toBeTruthy();

    await user.click(screen.getByRole('button', {name: /^Remove mapping 2/}));
    expect(screen.queryByRole('button', {name: /^Remove mapping/})).toBeNull();
  });

  it('on Next with no mappings, says one is needed and stays', async () => {
    const user = userEvent.setup();
    renderStep([]);

    await user.click(screen.getByRole('button', {name: 'Next: Map Encounter Codes'}));

    expect(await screen.findByText('Add at least one mapping to complete this task.')).toBeTruthy();
    expect(stub.navigate).not.toHaveBeenCalled();
  });

  it('on Next, once complete, opens the next unfinished task', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1)]);

    await user.click(screen.getByRole('button', {name: 'Next: Map Encounter Codes'}));

    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.ENCOUNTER}}));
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

  it('shows no errors on new rows when Add Mapping is clicked again, until Next', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1)]);

    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));
    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));
    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));

    expect(screen.queryByText('Enter a local code.')).toBeNull();

    await user.click(screen.getByRole('button', {name: 'Next: Map Encounter Codes'}));
    expect(await screen.findAllByText('Enter a local code.')).toHaveLength(3);
  });

  it('shows no error on a field until the user has been in it and left it', async () => {
    const user = userEvent.setup();
    renderStep([{sourceCode: 'W1'}]);
    const system = screen.getByRole('textbox', {name: 'Location.identifier system, mapping 1'});

    expect(screen.queryByText('Enter the identifier system.')).toBeNull();
    expect(screen.queryByText('Enter the identifier value.')).toBeNull();

    await user.click(system);
    expect(screen.queryByText('Enter the identifier system.')).toBeNull();

    await user.tab();
    expect(screen.getByText('Enter the identifier system.')).toBeTruthy();
    expect(screen.queryByText('Enter the identifier value.')).toBeNull();
  });

  it('shows no errors on a revisit before the user touches anything, even after an earlier Next', async () => {
    const user = userEvent.setup();
    renderStep([{sourceCode: 'W1'}]);
    await user.click(screen.getByRole('button', {name: 'Next: Map Encounter Codes'}));
    expect(await screen.findByText('Enter the identifier system.')).toBeTruthy();
    cleanup();

    renderStep([{sourceCode: 'W1'}]);

    expect(screen.queryByText('Enter the identifier system.')).toBeNull();
  });

  it('flags a duplicate identifier value while it is typed, before the field is left', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1), {...mapping(2), identifierSystem: mapping(1).identifierSystem, identifierValue: ''}]);
    const value = screen.getByRole('textbox', {name: 'Location.identifier value, mapping 2'});

    await user.type(value, 'LOC-1');

    expect(document.activeElement).toBe(value);
    expect(screen.getByText('This identifier system and value are already mapped.')).toBeTruthy();
    expect(value.getAttribute('aria-invalid')).toBe('true');

    await user.type(value, '0');
    expect(screen.queryByText('This identifier system and value are already mapped.')).toBeNull();
  });

  it('accepts a web address, urn:oid or urn:uuid as the identifier system, once the field is left', async () => {
    const user = userEvent.setup();
    renderStep([{sourceCode: 'W1'}]);
    const system = screen.getByRole('textbox', {name: 'Location.identifier system, mapping 1'});
    const message = 'Enter a web address (http:// or https://), a urn:oid: or a urn:uuid: value.';
    expect(system.getAttribute('placeholder')).toBe('e.g. https://hospital.org/fhir/location-id');

    await user.click(system);
    await user.paste('not a url');
    expect(screen.queryByText(message)).toBeNull();
    await user.tab();
    expect(screen.getByText(message)).toBeTruthy();

    await user.clear(system);
    await user.paste('urn:oid:2.16.840.1.113883.4.1');
    expect(screen.queryByText(message)).toBeNull();

    await user.clear(system);
    await user.paste('http://hospital.example.org/fhir/location');
    expect(screen.queryByText(message)).toBeNull();
  });

  it('warns while a completed task is edited, says it locks Generate Test Reports, and undoes the changes', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1)], new MockApiClient(), 'Complete');
    const header = within(screen.getByRole('heading', {level: 1}).closest('header') as HTMLElement);
    expect(header.getByText('Complete')).toBeTruthy();
    expect(screen.queryByText('You’re editing a completed task')).toBeNull();
    const value = screen.getByRole('textbox', {name: 'Location.identifier value, mapping 1'}) as HTMLInputElement;

    await user.type(value, 'X');
    expect(header.getByText('Editing')).toBeTruthy();
    expect(screen.getByText('You’re editing a completed task')).toBeTruthy();

    await user.clear(value);
    expect(header.getByText('Needs attention')).toBeTruthy();
    expect(screen.getByText('Generate Test Reports')).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Undo my changes'}));

    expect((screen.getByRole('textbox', {name: 'Location.identifier value, mapping 1'}) as HTMLInputElement).value).toBe('LOC-1');
    expect(screen.getByText('Changes undone. Everything is as it was.')).toBeTruthy();
    expect(screen.queryByText('You’re editing a completed task')).toBeNull();
    expect(header.getByText('Complete')).toBeTruthy();
    expect(document.activeElement).toBe(screen.getByRole('textbox', {name: 'Location.identifier value, mapping 1'}));
  });

  it('undoes a remove by putting the whole table back', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1), mapping(2), mapping(3)]);

    await user.click(screen.getByRole('button', {name: 'Remove mapping 1 (W1)'}));
    await user.click(await screen.findByRole('button', {name: 'Undo'}));

    expect(
      [1, 2, 3].map(n => (screen.getByRole('textbox', {name: `Your Code, mapping ${n}`}) as HTMLInputElement).value)
    ).toEqual(['W1', 'W2', 'W3']);
  });

  it('offers undo after a remove', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1), mapping(2)]);

    await user.click(screen.getByRole('button', {name: 'Remove mapping 1 (W1)'}));
    await user.click(await screen.findByRole('button', {name: 'Undo'}));

    expect((screen.getByRole('textbox', {name: 'Your Code, mapping 1'}) as HTMLInputElement).value).toBe('W1');
  });

  it('removes a row', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1), mapping(2)]);

    await user.click(screen.getByRole('button', {name: 'Remove mapping 1 (W1)'}));

    expect(
      (
        screen.getByRole('textbox', {
          name: 'Your Code, mapping 1'
        }) as HTMLInputElement
      ).value
    ).toBe('W2');
    expect(screen.queryByRole('textbox', {name: 'Your Code, mapping 2'})).toBeNull();
  });

  it('moves focus to the next mapping, or Add Mapping, after one is removed', async () => {
    const user = userEvent.setup();
    renderStep([mapping(1), mapping(2), mapping(3)]);

    await user.click(screen.getByRole('button', {name: 'Remove mapping 2 (W2)'}));
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('textbox', {name: /Code, mapping 2$/})));
    expect((document.activeElement as HTMLInputElement).value).toBe('W3');

    await user.click(screen.getByRole('button', {name: 'Remove mapping 2 (W3)'}));
    expect(document.activeElement).toBe(screen.getByRole('button', {name: 'Add Mapping'}));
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

  describe('HSLOC code field', () => {
    const picker = () => screen.getByRole('combobox', {name: /HSLOC Code, mapping 1/i}) as HTMLInputElement;

    it('empties the code from the cross button', async () => {
      const user = userEvent.setup();
      renderStep([mapping(1)]);
      await waitFor(() => expect(picker().value).toContain('1060-3'));

      await waitFor(() => expect(document.querySelector('.k-clear-value')).toBeTruthy());
      await user.click(document.querySelector('.k-clear-value') as HTMLElement);

      await waitFor(() => expect(picker().value).toBe(''));
    });

    it('lists only the codes that match the search, not the chosen one', async () => {
      const user = userEvent.setup();
      renderStep([mapping(1)]);

      await user.clear(picker());
      await user.type(picker(), 'burn');

      expect(await screen.findByRole('option', {name: /1026-4/})).toBeTruthy();
      await waitFor(() => expect(screen.queryByRole('option', {name: /1060-3/})).toBeNull());
    });

    it('asks the server once for a search, after the typing pauses', async () => {
      const user = userEvent.setup();
      const client = new MockApiClient();
      const page = vi.spyOn(client, 'getHslocCodesPage');
      renderStep([mapping(1)], client);
      await user.clear(picker());
      page.mockClear();

      await user.type(picker(), 'burn');

      await waitFor(() => expect(page).toHaveBeenCalledWith({page: 1, pageSize: HSLOC_PICKER_PAGE_SIZE, search: 'burn'}));
      expect(page.mock.calls.map(([request]) => request.search).filter(Boolean)).toEqual(['burn']);
    });

    it('keeps the name of a code chosen from a search', async () => {
      const user = userEvent.setup();
      const found = MOCK_HSLOC_CODES[MOCK_HSLOC_CODES.length - 1];
      renderStep([mapping(1)]);

      await user.clear(picker());
      await user.type(picker(), found.code);
      await user.click(await screen.findByRole('option', {name: new RegExp(found.code)}, {timeout: 5000}));

      await waitFor(() => expect(picker().value).toContain(found.cdcLabel ?? found.display));
    });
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
