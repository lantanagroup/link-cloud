import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {fireEvent, render, screen} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from 'i18next';
import {afterEach, beforeAll, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {EncounterCode, Paged} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {CODE_SEARCH, systemLabel} from './encounter.constants';
import {EncounterCodeDialog} from './EncounterCodeDialog';

const CPT_CODE: EncounterCode = {
  system: 'http://www.ama-assn.org/go/cpt',
  code: '99213',
  display: 'Office visit'
};
const SNOMED_CODE: EncounterCode = {
  system: 'http://snomed.info/sct',
  code: '308335008',
  display: 'Patient encounter procedure'
};

const PAGE_SIZE = CODE_SEARCH.REFERENCE_PAGE_SIZE;

function pageOf(items: EncounterCode[], totalCount = items.length): Paged<EncounterCode> {
  return {items, page: 1, pageSize: PAGE_SIZE, totalCount};
}

function renderDialog(api: MockApiClient, props: {usedTargets?: string[]} = {}) {
  const client = new QueryClient({defaultOptions: {queries: {retry: false}}});
  render(
    <QueryClientProvider client={client}>
      <ApiClientProvider client={api}>
        <EncounterCodeDialog open onClose={vi.fn()} usedTargets={props.usedTargets ?? []} />
      </ApiClientProvider>
    </QueryClientProvider>
  );
}

beforeAll(() => {
  i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
});

afterEach(() => vi.useRealTimers());

describe('systemLabel', () => {
  it('names CPT and SNOMED from the code system URL and keeps any other URL', () => {
    expect(systemLabel(CPT_CODE.system)).toBe('CPT');
    expect(systemLabel(SNOMED_CODE.system)).toBe('SNOMED');
    expect(systemLabel('https://example.org/other')).toBe('https://example.org/other');
  });
});

describe('EncounterCodeDialog', () => {
  it("shows a loading note, then the first page with the design's count and no action column", async () => {
    const api = new MockApiClient();
    const page = vi.spyOn(api, 'getEncounterCodesPage').mockResolvedValue(pageOf([CPT_CODE, SNOMED_CODE]));
    renderDialog(api);

    expect(screen.getByRole('dialog', {name: 'CPT / SNOMED reference'})).toBeTruthy();
    expect(screen.getByText('Standard visit-type codes. Codes used in your mappings are shown in bold.')).toBeTruthy();
    expect(screen.getByText('Loading codes…')).toBeTruthy();
    expect(await screen.findByText('99213')).toBeTruthy();
    expect(screen.getByText('Showing 2 codes')).toBeTruthy();
    expect(screen.getByRole('columnheader', {name: 'System'})).toBeTruthy();
    expect(screen.getByRole('columnheader', {name: 'Code'})).toBeTruthy();
    expect(screen.getByRole('columnheader', {name: 'Meaning'})).toBeTruthy();
    expect(screen.getByLabelText('Code system')).toBeTruthy();
    expect(screen.getByPlaceholderText('Code or meaning')).toBeTruthy();
    expect(screen.queryByRole('button', {name: /Select/})).toBeNull();
    expect(page).toHaveBeenCalledWith({page: 1, pageSize: PAGE_SIZE, search: undefined, system: undefined});
  });

  it('shows the codes already used in the mappings in bold', async () => {
    const api = new MockApiClient();
    vi.spyOn(api, 'getEncounterCodesPage').mockResolvedValue(pageOf([CPT_CODE, SNOMED_CODE]));
    renderDialog(api, {usedTargets: [`${CPT_CODE.system}|${CPT_CODE.code}`]});

    const used = await screen.findByText('99213');
    expect(used.tagName).toBe('STRONG');
    expect(screen.getByText('308335008').tagName).not.toBe('STRONG');
    expect(screen.getByText('(used in your mappings)')).toBeTruthy();
  });

  it('hints for 1-2 characters without searching, then searches from 3 after the debounce', async () => {
    const user = userEvent.setup();
    const api = new MockApiClient();
    const page = vi.spyOn(api, 'getEncounterCodesPage').mockResolvedValue(pageOf([CPT_CODE]));
    renderDialog(api);
    await screen.findByText('99213');

    const box = screen.getByRole('searchbox', {name: /Search codes/});
    await user.type(box, 'of');
    expect(screen.getByText('Type at least 3 characters to search.')).toBeTruthy();
    await new Promise(resolve => setTimeout(resolve, 400));
    expect(page.mock.calls.every(([request]) => request.search === undefined)).toBe(true);

    await user.type(box, 'f');
    await vi.waitFor(() =>
      expect(page).toHaveBeenLastCalledWith({
        page: 1,
        pageSize: PAGE_SIZE,
        search: 'off',
        system: undefined
      })
    );
    expect(screen.queryByText('Type at least 3 characters to search.')).toBeNull();
  });

  it('says nothing matched the search', async () => {
    const user = userEvent.setup();
    const api = new MockApiClient();
    vi.spyOn(api, 'getEncounterCodesPage').mockImplementation(async ({search}) => pageOf(search ? [] : [CPT_CODE]));
    renderDialog(api);
    await screen.findByText('99213');

    await user.type(screen.getByRole('searchbox', {name: /Search codes/}), 'zzz');
    expect(await screen.findByText('No codes match “zzz”')).toBeTruthy();
  });

  it('shows the error with a retry that loads again', async () => {
    const user = userEvent.setup();
    const api = new MockApiClient();
    const page = vi
      .spyOn(api, 'getEncounterCodesPage')
      .mockRejectedValueOnce(new Error('boom'))
      .mockResolvedValue(pageOf([CPT_CODE]));
    renderDialog(api);

    expect(await screen.findByText(/Encounter codes could not be loaded/)).toBeTruthy();
    await user.click(screen.getByRole('button', {name: 'Retry'}));
    expect(await screen.findByText('99213')).toBeTruthy();
    expect(page).toHaveBeenCalledTimes(2);
  });

  describe('scrolling', () => {
    const all = Array.from({length: 40}, (_, index) => ({...CPT_CODE, code: String(1000 + index)}));
    const serve = (api: MockApiClient, search?: string[]) =>
      vi.spyOn(api, 'getEncounterCodesPage').mockImplementation(async request => {
        if (request.search) {
          search?.push(request.search);
          return {items: [SNOMED_CODE], page: 1, pageSize: PAGE_SIZE, totalCount: 1};
        }
        const start = (request.page - 1) * request.pageSize;
        return {items: all.slice(start, start + request.pageSize), page: request.page, pageSize: request.pageSize, totalCount: all.length};
      });

    function scrollToEnd() {
      const region = screen.getByRole('region', {name: 'Encounter codes'});
      Object.defineProperty(region, 'clientHeight', {configurable: true, value: 100});
      Object.defineProperty(region, 'scrollHeight', {configurable: true, value: 400});
      region.scrollTop = 300;
      fireEvent.scroll(region);
    }

    it('appends the next page at the end of the scroll region, with no pager', async () => {
      const api = new MockApiClient();
      const page = serve(api);
      renderDialog(api);
      await screen.findByText('1000');

      expect(screen.queryByRole('navigation')).toBeNull();
      expect(screen.getByText('Showing 25 codes')).toBeTruthy();
      expect(page).toHaveBeenCalledTimes(1);

      scrollToEnd();
      expect(await screen.findByText('1039')).toBeTruthy();
      expect(screen.getByText('1000')).toBeTruthy();
      expect(page).toHaveBeenLastCalledWith(expect.objectContaining({page: 2}));
      expect(screen.getByText('Showing 40 codes')).toBeTruthy();
    });

    it('does not scroll-load before the end or once every code is loaded', async () => {
      const api = new MockApiClient();
      const page = serve(api);
      renderDialog(api);
      await screen.findByText('1000');

      const region = screen.getByRole('region', {name: 'Encounter codes'});
      Object.defineProperty(region, 'clientHeight', {configurable: true, value: 100});
      Object.defineProperty(region, 'scrollHeight', {configurable: true, value: 400});
      fireEvent.scroll(region);
      expect(page).toHaveBeenCalledTimes(1);

      scrollToEnd();
      await screen.findByText('1039');
      scrollToEnd();
      await new Promise(resolve => setTimeout(resolve, 50));
      expect(page).toHaveBeenCalledTimes(2);
    });

    it('restarts the list from the first page when the search changes', async () => {
      const user = userEvent.setup();
      const api = new MockApiClient();
      const searches: string[] = [];
      const page = serve(api, searches);
      renderDialog(api);
      await screen.findByText('1000');
      scrollToEnd();
      await screen.findByText('1039');

      await user.type(screen.getByRole('searchbox', {name: /Search codes/}), 'visit');
      expect(await screen.findByText('308335008')).toBeTruthy();
      expect(screen.queryByText('1000')).toBeNull();
      expect(page).toHaveBeenLastCalledWith({page: 1, pageSize: PAGE_SIZE, search: 'visit', system: undefined});
    });
  });
});
