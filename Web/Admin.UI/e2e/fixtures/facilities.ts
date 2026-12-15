import { Route } from '@playwright/test';
import { IFacilityConfigModel, PagedFacilityConfigModel } from '../../src/app/interfaces/tenant/facility-config-model.interface';

export const testFacilities: IFacilityConfigModel[] = [
  {
    id: '11111111-1111-1111-1111-111111111111',
    facilityId: 'TestFacility01',
    facilityName: 'General Hospital One',
    timeZone: 'America/New_York',
    // Epic on the first facility and none on the second, so the Vendor column is exercised
    // both ways — a facility without a vendor is a supported state.
    vendor: { id: 'epic-id', name: 'Epic' },
    scheduledReports: { daily: [], weekly: [], monthly: ['NHSNdQMAcuteCareHospitalInitialPopulation'] },
    isDeleted: false,
  },
  {
    id: '22222222-2222-2222-2222-222222222222',
    facilityId: 'TestFacility02',
    facilityName: 'Community Medical Center',
    timeZone: 'America/Chicago',
    scheduledReports: { daily: [], weekly: [], monthly: [] },
    isDeleted: false,
  },
];

export function pagedFacilities(records: IFacilityConfigModel[] = testFacilities): PagedFacilityConfigModel {
  return {
    records,
    metadata: {
      pageSize: 10,
      // The service decrements pageNumber for zero-based Material paging; serve 1-based.
      pageNumber: 1,
      totalCount: records.length,
      totalPages: Math.max(1, Math.ceil(records.length / 10)),
    },
  };
}

/**
 * Handler for GET /api/facility searched by one facility id, as the report grids do to label each
 * facility. Answers with that facility when it is in `records`, and with no content (204) otherwise,
 * as Tenant does.
 */
export function facilitySearch(records: IFacilityConfigModel[] = testFacilities): (route: Route) => Promise<void> {
  return async (route: Route) => {
    const facilityId = new URL(route.request().url()).searchParams.get('facilityId');
    const matches = records.filter((f) => f.facilityId === facilityId);
    if (matches.length === 0) {
      await route.fulfill({ status: 204 });
      return;
    }
    await route.fulfill({ status: 200, json: pagedFacilities(matches) });
  };
}

/** Shape of GET /api/facility/list — { [facilityId]: facilityName }. */
export function facilityLookup(records: IFacilityConfigModel[] = testFacilities): Record<string, string> {
  return Object.fromEntries(records.map((f) => [f.facilityId, f.facilityName]));
}
