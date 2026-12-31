import {QueryClientProvider} from '@tanstack/react-query';
import {fireEvent, render, screen, waitFor, within} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {EncounterTaskValues} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {ROUTE_ID} from '../../../routing/constants';
import {ENCOUNTER_TASK, MAPPING_TABLE_PAGE_SIZE} from '../../../shared/appConstants';
import {TaskFooterHost, TaskFooterProvider} from '../../TaskFooterHost';
import {CODE_SEARCH} from './encounter.constants';
import {queryClientWithTasks} from '../../taskStatusTestKit';
import {EncounterStep} from './EncounterStep';
import type {EncounterStepProps} from './types';

const stub = vi.hoisted(() => ({
  navigate: vi.fn(),
  leaveGuard: vi.fn(),
  saveBlob: vi.fn()
}));

vi.mock('../../../routing/RouterProvider', () => ({
  useRouter: () => ({navigate: stub.navigate}),
  useLeaveGuard: stub.leaveGuard
}));
vi.mock('../../../shared/saveBlob', () => ({saveBlob: stub.saveBlob}));

const SYSTEM = 'https://mysite.org/fhir/encounter-type';
const TARGET = 'http://www.ama-assn.org/go/cpt|99221';

const READY: EncounterTaskValues = {
  codeSystems: [SYSTEM],
  mappings: [
    {
      system: SYSTEM,
      code: 'IP',
      display: 'Initial hospital care',
      encounterType: TARGET
    }
  ]
};

function renderStep(values: EncounterTaskValues = {}, client = new MockApiClient()) {
  const task: EncounterStepProps['task'] = {
    key: ENCOUNTER_TASK,
    status: 'InProgress',
    rowVersion: null,
    values,
    evidence: {}
  };
  const onSaved = vi.fn();
  render(
    <QueryClientProvider client={queryClientWithTasks(['Facility', 'Server', 'Hsloc'])}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <TaskFooterProvider>
            <EncounterStep facilityId="FAC-1" task={task} onSaved={onSaved} />
            <TaskFooterHost />
          </TaskFooterProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
  return {onSaved, client};
}

describe('EncounterStep', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  beforeEach(() => {
    stub.navigate.mockClear();
    stub.leaveGuard.mockClear();
    stub.saveBlob.mockClear();
    window.sessionStorage.clear();
    window.localStorage.clear();
  });

  it("starts with one blank code system and one blank mapping, with only the design's text", () => {
    renderStep();

    expect(screen.getByRole('heading', {level: 1, name: 'Map Encounter Codes'})).toBeTruthy();
    expect(screen.getByText('Map each local Encounter.type code to a standard CPT or SNOMED code.')).toBeTruthy();
    expect(screen.getByRole('heading', {level: 2, name: 'Encounter.type Code Mappings'})).toBeTruthy();
    expect(screen.getByText('Enter each code exactly as it appears in your EHR, including capitals.')).toBeTruthy();
    expect(screen.getByRole('button', {name: 'CPT / SNOMED reference'})).toBeTruthy();
    expect(screen.getByRole('textbox', {name: /Encounter\.type Code System/})).toBeTruthy();
    expect(screen.getByPlaceholderText('e.g. https://mysite.org/fhir/encounter-type')).toBeTruthy();
    expect(screen.getByText('Local Encounter.type Code Mappings')).toBeTruthy();
    expect(screen.getByRole('columnheader', {name: 'Encounter.type code'})).toBeTruthy();
    expect(screen.getByRole('columnheader', {name: 'CPT or SNOMED code'})).toBeTruthy();
    expect(screen.getByRole('columnheader', {name: 'Remove'})).toBeTruthy();
    expect(screen.getAllByRole('textbox', {name: 'Encounter.type code, mapping 1'})).toHaveLength(1);
    expect(screen.getByRole('combobox', {name: /CPT or SNOMED code, mapping 1/})).toBeTruthy();
    expect(screen.getByPlaceholderText('Type to search CPT or SNOMED codes…')).toBeTruthy();
    expect(screen.queryByRole('button', {name: /^Remove mapping/})).toBeNull();
    expect(
      screen.getByText('Does your EHR use more than one Encounter.type code system? Add each one with its own mappings.')
    ).toBeTruthy();
    expect(screen.queryByText(/Complete the worksheet/)).toBeNull();
    expect(screen.queryByText(/Autofill Information/)).toBeNull();
    expect(screen.queryByText(/Recommended Support/)).toBeNull();
    expect(screen.queryByText(/NHSN requires facilities/)).toBeNull();
    expect(stub.leaveGuard).toHaveBeenCalledWith(expect.any(Function), false);
  });

  it('shows saved mappings with the chosen reference code, even when it is not in a search result', () => {
    renderStep(READY);

    expect((screen.getByRole('textbox', {name: /Encounter\.type Code System/}) as HTMLInputElement).value).toBe(SYSTEM);
    expect(screen.getByDisplayValue('CPT 99221 · Initial hospital care')).toBeTruthy();
  });

  it('adds and removes a mapping, offering Remove only while a group has several', async () => {
    const user = userEvent.setup();
    renderStep(READY);

    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));
    expect(screen.getAllByRole('textbox', {name: /^Encounter\.type code, mapping/})).toHaveLength(2);

    await user.click(screen.getByRole('button', {name: 'Remove mapping 2'}));
    expect(screen.getAllByRole('textbox', {name: /^Encounter\.type code, mapping/})).toHaveLength(1);
    expect(screen.queryByRole('button', {name: /^Remove mapping/})).toBeNull();
    await user.click(screen.getByRole('button', {name: 'Undo'}));
    expect(screen.getAllByRole('textbox', {name: /^Encounter\.type code, mapping/})).toHaveLength(2);
  });

  it('pages the mappings, opening the page with a new row', async () => {
    const user = userEvent.setup();
    renderStep({
      codeSystems: [SYSTEM],
      mappings: Array.from({length: MAPPING_TABLE_PAGE_SIZE}, (_, at) => ({system: SYSTEM, code: `C${at}`, encounterType: TARGET}))
    });
    const codes = () => screen.getAllByRole('textbox', {name: /^Encounter\.type code, mapping/});
    expect(screen.queryByRole('button', {name: 'Next page'})).toBeNull();

    await user.click(screen.getByRole('button', {name: 'Add Mapping'}));

    expect(codes()).toHaveLength(1);
    expect(screen.getByRole('textbox', {name: `Encounter.type code, mapping ${MAPPING_TABLE_PAGE_SIZE + 1}`})).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Previous page'}));
    expect(codes()).toHaveLength(MAPPING_TABLE_PAGE_SIZE);
  });

  it.each(['Next: Configure Patient of Interest List', 'Show me', 'Previous'])(
    'takes the user to a duplicate on a later page from %s',
    async button => {
      const user = userEvent.setup();
      const count = MAPPING_TABLE_PAGE_SIZE + 3;
      renderStep({
        codeSystems: [SYSTEM],
        mappings: Array.from({length: count}, (_, at) => ({system: SYSTEM, code: at === count - 1 ? 'C0' : `C${at}`, encounterType: TARGET}))
      });
      const name = `Encounter.type code, mapping ${count}`;
      expect(screen.queryByRole('textbox', {name})).toBeNull();

      await user.click(screen.getByRole('button', {name: button}));

      await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('textbox', {name})));
      expect(screen.getByRole('textbox', {name}).closest('tr')?.className).toContain('nhsn-link__ds-table-row--invalid');
      expect(stub.navigate).not.toHaveBeenCalled();
    }
  );

  it('steps through the problem rows across pages with repeated Show me', async () => {
    const user = userEvent.setup();
    const count = MAPPING_TABLE_PAGE_SIZE + 3;
    renderStep({
      codeSystems: [SYSTEM],
      mappings: Array.from({length: count}, (_, at) => ({system: SYSTEM, code: at === 1 ? '' : at === count - 1 ? 'C0' : `C${at}`, encounterType: TARGET}))
    });
    const focused = (n: number) =>
      waitFor(() => expect(document.activeElement).toBe(screen.getByRole('textbox', {name: `Encounter.type code, mapping ${n}`})));

    await user.click(screen.getByRole('button', {name: 'Show me'}));
    await focused(2);
    await user.click(screen.getByRole('button', {name: 'Next missing item'}));
    await focused(count);
    await user.click(screen.getByRole('button', {name: 'Next missing item'}));
    await focused(2);
  });

  it('holds Add Code System until the existing address is filled in', async () => {
    const user = userEvent.setup();
    renderStep();
    const add = screen.getByRole('button', {name: 'Add Code System'}) as HTMLButtonElement;

    expect(add.disabled).toBe(true);

    await user.type(screen.getByRole('textbox', {name: /Encounter\.type Code System/}), SYSTEM);
    expect(add.disabled).toBe(false);
  });

  const systems = () => screen.getAllByRole('textbox', {name: /^Encounter\.type Code System/}) as HTMLInputElement[];
  it('confirms before removing a code system with mappings', async () => {
    const user = userEvent.setup();
    const other = 'https://mysite.org/fhir/other';
    renderStep({codeSystems: [SYSTEM, other], mappings: [...READY.mappings!, {system: other, code: 'OP', encounterType: TARGET}]});

    await user.click(screen.getByRole('button', {name: 'Remove System'}));
    const dialog = screen.getByRole('dialog', {name: 'Remove Code System'});
    expect(within(dialog).getByText('Are you sure you want to remove this code system? Its mappings will also be removed.')).toBeTruthy();

    await user.click(within(dialog).getByRole('button', {name: 'Cancel'}));
    expect(systems()).toHaveLength(2);
    expect(document.activeElement).toBe(screen.getByRole('button', {name: 'Remove System'}));

    await user.click(screen.getByRole('button', {name: 'Remove System'}));
    await user.click(screen.getByRole('button', {name: 'Delete'}));
    expect(systems()).toHaveLength(1);
    expect(document.activeElement).toBe(systems()[0]);
  });

  it('adds a second code system and removes it with an undo', async () => {
    const user = userEvent.setup();
    renderStep(READY);

    await user.click(screen.getByRole('button', {name: 'Add Code System'}));
    expect(screen.getByRole('heading', {level: 2, name: 'Encounter.type Code System 2'})).toBeTruthy();
    expect(screen.getByText('Additional code system')).toBeTruthy();
    expect(screen.getAllByRole('textbox', {name: /^Encounter\.type Code System/})).toHaveLength(2);

    await user.click(screen.getByRole('button', {name: 'Remove System'}));
    expect(screen.queryByRole('heading', {level: 2, name: 'Encounter.type Code System 2'})).toBeNull();
    expect(screen.getByText('Code system removed.')).toBeTruthy();

    await user.click(screen.getByRole('button', {name: 'Undo'}));
    expect(screen.getByRole('heading', {level: 2, name: 'Encounter.type Code System 2'})).toBeTruthy();
  });

  const codes = () => screen.getAllByRole('textbox', {name: /^Encounter\.type code, mapping/}) as HTMLInputElement[];
  it('moves focus to the next mapping, or Add Mapping, after one is removed', async () => {
    const user = userEvent.setup();
    renderStep({codeSystems: [SYSTEM], mappings: ['A', 'B', 'C'].map(code => ({system: SYSTEM, code, encounterType: TARGET}))});

    await user.click(screen.getByRole('button', {name: 'Remove mapping 2'}));
    await waitFor(() => expect(document.activeElement).toBe(codes()[1]));
    expect(codes()[1].value).toBe('C');

    await user.click(screen.getByRole('button', {name: 'Remove mapping 2'}));
    expect(document.activeElement).toBe(screen.getByRole('button', {name: 'Add Mapping'}));
  });

  it('moves focus to the remaining address after a code system is removed', async () => {
    const user = userEvent.setup();
    renderStep(READY);

    await user.click(screen.getByRole('button', {name: 'Add Code System'}));
    await user.click(screen.getByRole('button', {name: 'Remove System'}));

    expect(document.activeElement).toBe(systems()[0]);
  });

  it('shows a code system that is not an https address once the field is left', async () => {
    const user = userEvent.setup();
    renderStep();
    const system = screen.getByRole('textbox', {name: /Encounter\.type Code System/});

    await user.type(system, 'http://mysite.org');
    expect(screen.queryByText('Use a web address that starts with https://.')).toBeNull();
    await user.tab();

    expect(screen.getByText('Use a web address that starts with https://.')).toBeTruthy();
  });

  it("shows every missing value on Show me, in the design's words", async () => {
    const user = userEvent.setup();
    renderStep({mappings: [{code: 'IP'}, {encounterType: TARGET}]});

    await user.click(screen.getByRole('button', {name: 'Show me'}));

    expect(screen.getByText('Enter the Encounter.type Code System. It is a web address.')).toBeTruthy();
    expect(screen.getByText('Enter the Encounter.type code.')).toBeTruthy();
    expect(screen.getByText('Missing CPT or SNOMED code. Select one, or clear this mapping.')).toBeTruthy();
  });

  it('asks for at least one mapping when there is none', async () => {
    const user = userEvent.setup();
    renderStep();

    await user.click(screen.getByRole('button', {name: 'Show me'}));

    expect(screen.getByText('Add at least one Encounter.type code mapping.')).toBeTruthy();
  });

  it('marks a repeated code as a duplicate and names it', async () => {
    const user = userEvent.setup();
    const row = READY.mappings![0];
    renderStep({...READY, mappings: [row, {...row}]});

    await user.click(screen.getByRole('button', {name: 'Show me'}));

    expect(screen.getAllByText('Code IP is mapped twice in this code system. Remove one.').length).toBeGreaterThan(0);
  });

  const systemInput = (at: number) => screen.getAllByRole('textbox', {name: /^Encounter\.type Code System/})[at] as HTMLInputElement;
  const codesIn = (at: number) =>
    within(screen.getAllByRole('group', {name: 'Local Encounter.type Code Mappings'})[at])
      .getAllByRole('textbox', {name: /^Encounter\.type code, mapping/})
      .map(input => (input as HTMLInputElement).value);

  it('flags a repeated code system address and keeps new mappings under it', async () => {
    const user = userEvent.setup();
    renderStep(READY);

    await user.click(screen.getByRole('button', {name: 'Add Code System'}));
    await user.click(systemInput(1));
    await user.paste(SYSTEM);
    await user.tab();
    expect(screen.getAllByText('Code system already added')).toHaveLength(1);

    await user.type(within(screen.getAllByRole('group', {name: 'Local Encounter.type Code Mappings'})[1]).getByRole('textbox'), 'IP');
    await user.tab();

    expect(codesIn(0)).toEqual(['IP']);
    expect(codesIn(1)).toEqual(['IP']);
    expect(screen.queryByText(/is mapped twice/)).toBeNull();
    await user.click(screen.getByRole('button', {name: 'Next: Configure Patient of Interest List'}));
    expect(stub.navigate).not.toHaveBeenCalled();
  });

  it("keeps a system's mappings in it while its address matches another and after", async () => {
    const user = userEvent.setup();
    const other = 'https://mysite.org/fhir/other';
    renderStep({codeSystems: [SYSTEM, other], mappings: [...READY.mappings!, {system: other, code: 'OP', encounterType: TARGET}]});

    await user.clear(systemInput(1));
    await user.click(systemInput(1));
    await user.paste(SYSTEM);
    await user.tab();
    expect(codesIn(0)).toEqual(['IP']);
    expect(codesIn(1)).toEqual(['OP']);
    expect(screen.getByText('Code system already added')).toBeTruthy();

    await user.clear(systemInput(1));
    await user.paste(other);
    await user.tab();
    expect(codesIn(0)).toEqual(['IP']);
    expect(codesIn(1)).toEqual(['OP']);
    expect(screen.queryByText('Code system already added')).toBeNull();
  });

  it('opens the reference table, browse only', async () => {
    const user = userEvent.setup();
    renderStep(READY);

    await user.click(screen.getByRole('button', {name: 'CPT / SNOMED reference'}));

    expect(await screen.findByRole('dialog', {name: 'CPT / SNOMED reference'})).toBeTruthy();
    expect(screen.queryByRole('button', {name: /^Select code/})).toBeNull();
  });

  it('searches the reference codes from three characters and stores the chosen one', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const page = vi.spyOn(client, 'getEncounterCodesPage').mockResolvedValue({
      items: [{system: 'http://snomed.info/sct', code: '32485007', display: 'Hospital admission'}],
      page: 1,
      pageSize: 10,
      totalCount: 1
    });
    const save = vi.spyOn(client, 'saveOnboardingTask');
    renderStep({codeSystems: [SYSTEM], mappings: [{system: SYSTEM, code: 'INPT'}]}, client);

    const box = screen.getByRole('combobox', {name: /CPT or SNOMED code, mapping 1/});
    await user.type(box, 'ho');
    expect(page).not.toHaveBeenCalledWith(expect.objectContaining({pageSize: 10}));
    await user.type(box, 's');
    await waitFor(() => expect(page).toHaveBeenCalledWith({page: 1, pageSize: 10, search: 'hos', system: undefined}));
    await user.click(await screen.findByText('SNOMED 32485007 · Hospital admission'));

    await waitFor(() => expect(save).toHaveBeenCalled(), {timeout: 4000});
    expect(save).toHaveBeenLastCalledWith(
      ENCOUNTER_TASK,
      {
        codeSystems: [SYSTEM],
        systemIds: ['system-0'],
        mappings: [{system: SYSTEM, systemId: 'system-0', code: 'INPT', display: 'Hospital admission', encounterType: 'http://snomed.info/sct|32485007'}]
      },
      null,
      expect.anything()
    );
  });

  it('fetches the next page when the code list is scrolled to its end and appends it', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const code = (n: number) => ({system: 'http://snomed.info/sct', code: String(n), display: `Admission ${n}`});
    const page = vi
      .spyOn(client, 'getEncounterCodesPage')
      .mockImplementation(({page: number}) => Promise.resolve({items: [code(number)], page: number, pageSize: 1, totalCount: 2}));
    renderStep({}, client);

    await user.type(screen.getByRole('combobox', {name: /CPT or SNOMED code, mapping 1/}), 'adm');
    const list = (await screen.findByRole('listbox')).parentElement as HTMLElement;
    await screen.findByText('SNOMED 1 · Admission 1', undefined, {timeout: 4000});
    Object.defineProperty(list, 'clientHeight', {configurable: true, value: 100});
    Object.defineProperty(list, 'scrollHeight', {configurable: true, value: 300});
    list.scrollTop = 200;
    fireEvent.scroll(list);

    expect(await screen.findByText('SNOMED 2 · Admission 2', undefined, {timeout: 4000})).toBeTruthy();
    expect(screen.getByText('SNOMED 1 · Admission 1')).toBeTruthy();
    expect(page).toHaveBeenLastCalledWith(expect.objectContaining({page: 2, search: 'adm'}));
  });

  it('opens an emptied code box the same way as one never searched, sending no unfiltered search', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const page = vi.spyOn(client, 'getEncounterCodesPage');
    renderStep({}, client);
    const box = screen.getByRole('combobox', {name: /CPT or SNOMED code, mapping 1/});

    await user.type(box, 'adm');
    await waitFor(() => expect(page).toHaveBeenCalled(), {timeout: 4000});
    await user.clear(box);
    await user.tab();
    await new Promise(resolve => setTimeout(resolve, CODE_SEARCH.DEBOUNCE_MS * 2));
    await user.click(box.closest('.k-combobox')!.querySelector('.k-input-button') as HTMLElement);

    expect(await screen.findByText(/at least 3 characters/)).toBeTruthy();
    expect(screen.queryAllByRole('option')).toHaveLength(0);
    for (const [request] of page.mock.calls) {
      expect(request.search).toBe('adm');
    }
  });

  it('says when no reference code matches', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    vi.spyOn(client, 'getEncounterCodesPage').mockResolvedValue({items: [], page: 1, pageSize: 10, totalCount: 0});
    renderStep({}, client);

    await user.type(screen.getByRole('combobox', {name: /CPT or SNOMED code, mapping 1/}), 'zzz');

    expect(await screen.findByText('No codes match “zzz”')).toBeTruthy();
  });

  it('saves the flat values the BFF expects', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const save = vi.spyOn(client, 'saveOnboardingTask');
    renderStep({}, client);

    await user.type(screen.getByRole('textbox', {name: /Encounter\.type Code System/}), SYSTEM);
    await user.type(screen.getByRole('textbox', {name: 'Encounter.type code, mapping 1'}), 'IP');

    await waitFor(() => expect(save).toHaveBeenCalled(), {timeout: 4000});
    expect(save).toHaveBeenLastCalledWith(
      ENCOUNTER_TASK,
      {codeSystems: [SYSTEM], systemIds: ['system-0'], mappings: [{system: SYSTEM, systemId: 'system-0', code: 'IP'}]},
      null,
      expect.anything()
    );
  });

  it('goes back to HSLOC and, once complete, on to the next task', async () => {
    const user = userEvent.setup();
    renderStep(READY);

    const next = await screen.findByRole('button', {name: 'Next: Configure Patient of Interest List'});
    await waitFor(() => expect((next as HTMLButtonElement).disabled).toBe(false));
    await user.click(screen.getByRole('button', {name: 'Previous'}));
    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.HSLOC}}));
    await user.click(next);
    await waitFor(() => expect(stub.navigate).toHaveBeenCalledWith({to: {id: ROUTE_ID.POI}}));
  });

  it('downloads the worksheet, and says when it could not', async () => {
    const user = userEvent.setup();
    const client = new MockApiClient();
    const blob = new Blob(['x']);
    const getWorksheet = vi.spyOn(client, 'getWorksheet');
    getWorksheet.mockResolvedValueOnce(blob).mockRejectedValueOnce(new Error('offline'));
    renderStep(READY, client);

    await user.click(screen.getByRole('button', {name: 'Download worksheet'}));
    await waitFor(() => expect(stub.saveBlob).toHaveBeenCalledWith(blob, 'encounter_mappings.xlsx'));
    expect(getWorksheet).toHaveBeenCalledWith('encounter-mappings', i18n.language);

    await user.click(screen.getByRole('button', {name: 'Download worksheet'}));
    expect(await screen.findByText('The worksheet couldn’t be downloaded. Try again.')).toBeTruthy();
    expect(
      within(document.body).getAllByRole('button', {
        name: 'Download worksheet'
      })
    ).toHaveLength(1);
  });
});
