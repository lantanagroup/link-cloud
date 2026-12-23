import {beforeEach, describe, expect, it} from 'vitest';
import {MockApiClient} from './MockApiClient';
import {mockFacilityStatus} from './facilityTask';

describe('mockFacilityStatus', () => {
  it('is Complete once the EHR is chosen and the time zone is filled in', () => {
    expect(mockFacilityStatus({timeZone: 'America/Chicago'}, 'Epic')).toBe('Complete');
    expect(mockFacilityStatus({timeZone: 'America/Chicago'}, undefined)).toBe('InProgress');
    expect(mockFacilityStatus({timeZone: ' '}, 'Epic')).toBe('InProgress');
  });
});

describe('MockApiClient Facility save', () => {
  beforeEach(() => window.localStorage.clear());

  it('returns Facility Details as complete in the saved task list, as the BFF does', async () => {
    const api = new MockApiClient('mock-facility', 'Mock Facility');
    await api.selectVendor('Epic');

    const saved = await api.saveOnboardingTask('Facility', {timeZone: 'America/Chicago'}, null);

    expect(saved.tasks.find(state => state.key === 'Facility')?.status).toBe('Complete');
  });
});
