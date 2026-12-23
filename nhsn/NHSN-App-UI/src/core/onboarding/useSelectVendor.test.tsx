import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {act, renderHook, screen} from '@testing-library/react';
import i18n from 'i18next';
import type {ReactNode} from 'react';
import {beforeAll, describe, expect, it, vi} from 'vitest';
import {MockApiClient} from '../../shell/mocks/MockApiClient';
import {ApiClientProvider} from '../api/ApiClientContext';
import type {UserInfoResponse} from '../api/contracts';
import bundledCommon from '../localization/bundled/common.json';
import bundledOnboarding from '../localization/bundled/onboarding.json';
import {NotificationProvider} from '../notifications/NotificationProvider';
import {ONBOARDING_TASKS_QUERY_KEY, QUERY_KEYS, VENDOR_CHANGE_QUERY_KEYS} from '../shared/appConstants';
import {useSelectVendor} from './useSelectVendor';

function setup(api: MockApiClient, onSaved = vi.fn()) {
  const client = new QueryClient({defaultOptions: {queries: {retry: false}}});
  client.setQueryData<Partial<UserInfoResponse>>([QUERY_KEYS.USER_INFO], {facilityId: 'f-1'});
  const invalidate = vi.spyOn(client, 'invalidateQueries');
  const wrapper = ({children}: {children: ReactNode}) => (
    <QueryClientProvider client={client}>
      <ApiClientProvider client={api}>
        <NotificationProvider>{children}</NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
  const {result} = renderHook(() => useSelectVendor(onSaved), {wrapper});
  return {client, invalidate, onSaved, result};
}

beforeAll(() => {
  i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
});

describe('useSelectVendor', () => {
  it('saves the EHR, stores it on the user at once, and refreshes what depends on it', async () => {
    const api = new MockApiClient();
    const {client, invalidate, onSaved, result} = setup(api);

    await act(() => result.current.select.mutateAsync('Cerner'));

    expect(onSaved).toHaveBeenCalledTimes(1);
    expect(client.getQueryData<UserInfoResponse>([QUERY_KEYS.USER_INFO])?.vendor).toBe('Cerner');
    expect(client.getQueryData(ONBOARDING_TASKS_QUERY_KEY)).toBeTruthy();
    VENDOR_CHANGE_QUERY_KEYS.forEach(queryKey => expect(invalidate).toHaveBeenCalledWith({queryKey}));
    expect(invalidate).toHaveBeenCalledWith({queryKey: [QUERY_KEYS.USER_INFO]});
    expect(await screen.findByText(/Cerner/)).toBeTruthy();
  });

  it('keeps the user unchanged and says so when the save fails', async () => {
    const api = new MockApiClient();
    vi.spyOn(api, 'selectVendor').mockRejectedValue(new Error('down'));
    const {client, onSaved, result} = setup(api);

    await act(() => result.current.select.mutateAsync('Cerner').catch(() => undefined));

    expect(onSaved).not.toHaveBeenCalled();
    expect(client.getQueryData<UserInfoResponse>([QUERY_KEYS.USER_INFO])?.vendor).toBeUndefined();
    expect(await screen.findByText(/Choose it again to retry/)).toBeTruthy();
  });
});
