import {QueryClientProvider} from '@tanstack/react-query';
import {render, screen} from '@testing-library/react';
import i18n from 'i18next';
import {beforeAll, beforeEach, vi} from 'vitest';
import type {ApiClient} from '../../../api/ApiClient';
import {ApiClientProvider} from '../../../api/ApiClientContext';
import type {CensusPullResponse, EhrVendor, OnboardingTaskDetail, OnboardingTaskKey, PoiTaskValues, TaskEvidence} from '../../../api/contracts';
import bundledCommon from '../../../localization/bundled/common.json';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {NotificationProvider} from '../../../notifications/NotificationProvider';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {TaskFooterHost, TaskFooterProvider} from '../../TaskFooterHost';
import {queryClientWithTasks} from '../../taskStatusTestKit';
import {POI_TASK} from './constants';
import {PoiStep} from './PoiStep';

export const FIRST_LABEL = 'Admit - Within 24 Hours';

export const COMPLETE: PoiTaskValues = {
  patientListIds: Object.fromEntries(CENSUS_LIST_KEYS.map((key, index) => [key, `LIST-${index + 1}`])),
  acquisitionFrequency: 'PT1H0M'
};

export function renderPoi(
  client: ApiClient,
  values: PoiTaskValues = {},
  evidence: TaskEvidence = {},
  status: OnboardingTaskDetail<typeof POI_TASK>['status'] = 'InProgress',
  vendor: EhrVendor = 'Epic',
  completed: OnboardingTaskKey[] = ['Facility', 'Server', 'Hsloc', 'Encounter']
) {
  render(
    <QueryClientProvider client={queryClientWithTasks(completed)}>
      <ApiClientProvider client={client}>
        <NotificationProvider>
          <TaskFooterProvider>
            <PoiStep
              facilityId="FAC-1"
              vendor={vendor}
              task={{key: POI_TASK, status, rowVersion: null, values, evidence}}
              onSaved={vi.fn()}
              onReload={vi.fn()}
            />
            <TaskFooterHost />
          </TaskFooterProvider>
        </NotificationProvider>
      </ApiClientProvider>
    </QueryClientProvider>
  );
  return client;
}

export const spin = (name: string) => screen.getByRole('spinbutton', {name: new RegExp(`^${name}`)}) as HTMLInputElement;

export const box = (name: string) => screen.getByRole('textbox', {name: new RegExp(`^${name}`)}) as HTMLInputElement;

/** Loads the translations and clears the browser storage the mock client and the autosave use. */
export function useCleanPoiStorage() {
  beforeAll(() => {
    i18n.addResourceBundle('en-US', 'common', bundledCommon, true, true);
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  });

  beforeEach(() => {
    window.sessionStorage.clear();
    window.localStorage.clear();
  });
}

export const pulled = (counts: Array<number | null>, failedListKey?: CensusPullResponse['failedListKey']): CensusPullResponse => ({
  rowVersion: 'v2',
  tasks: [],
  allListsFound: counts.every(count => count !== null),
  failedListKey,
  lists: CENSUS_LIST_KEYS.map((listKey, index) => ({
    listKey,
    found: counts[index] !== null,
    patientCount: counts[index] ?? undefined
  }))
});
