import i18n from 'i18next';
import {QueryClient, QueryClientProvider} from '@tanstack/react-query';
import {render, screen} from '@testing-library/react';
import {beforeAll, beforeEach, describe, expect, it, vi} from 'vitest';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {UserInfoResponse} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {HelpProvider} from '../../../help';
import {TaskFooterHost, TaskFooterProvider} from '../../TaskFooterHost';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {ROOT_BASE_URL} from '../../../routing/constants';
import {createMemoryHistory} from '../../../routing/history';
import {RouterProvider} from '../../../routing/RouterProvider';
import {MockApiClient} from '../../../../shell/mocks/MockApiClient';
import {FacilityInfoScreen} from './FacilityInfoScreen';

const USER: UserInfoResponse = {
  accessState: 'Allowed',
  email: 'admin@example.invalid',
  name: 'Admin',
  isFacilityAdmin: true,
  isOnboarded: false,
  hasFacility: true,
  facilityId: 'FAC-1',
  facilityName: 'XYZ Facility',
  groups: [],
  availableNavigation: [],
  vendor: 'Epic'
};

describe('FacilityInfoScreen on a second visit', () => {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
  });
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
  });

  it('waits for the task to be read again, so no edit is sent with the first visit’s row version', async () => {
    const client = new MockApiClient();
    vi.spyOn(client, 'getReportingPlan').mockResolvedValue({rows: []});
    const queryClient = new QueryClient({
      defaultOptions: {
        queries: {retry: false, refetchOnWindowFocus: false}
      }
    });
    const visit = () => (
      <QueryClientProvider client={queryClient}>
        <ApiClientProvider client={client}>
          <NotificationProvider>
            <RouterProvider baseUrl={ROOT_BASE_URL} history={createMemoryHistory('/onboarding/facility')} user={USER}>
              <HelpProvider>
                <TaskFooterProvider>
                  <FacilityInfoScreen user={USER} />
                  <TaskFooterHost />
                </TaskFooterProvider>
              </HelpProvider>
            </RouterProvider>
          </NotificationProvider>
        </ApiClientProvider>
      </QueryClientProvider>
    );

    const first = render(visit());
    await screen.findByText('Confirm your facility and the time zone NHSN uses for it.');
    first.unmount();
    await new Promise(resolve => setTimeout(resolve, 50));

    vi.spyOn(client, 'getOnboardingTask').mockImplementation(() => new Promise(() => undefined));
    render(visit());
    await new Promise(resolve => setTimeout(resolve, 300));

    expect(screen.queryByText('Confirm your facility and the time zone NHSN uses for it.')).toBeNull();
  });
});
