import { Injector, runInInjectionContext } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of, Subject, throwError } from 'rxjs';

import { ReportScheduleGridBase } from './report-schedule-grid.base';
import { IFacilityConfigModel } from '../../interfaces/tenant/facility-config-model.interface';
import { IReportSchedule } from '../../interfaces/report/report-schedule.interface';
import { AggregationService } from '../../services/gateway/aggregation/aggregation.service';
import { ReportService } from '../../services/gateway/report/report.service';
import { TenantService } from '../../services/gateway/tenant/tenant.service';
import { LoadingService } from '../../services/loading.service';

class TestGrid extends ReportScheduleGridBase {
  protected get facilityFilter(): string | undefined {
    return undefined;
  }

  stuckOnly = false;

  protected override get stuckFilter(): boolean {
    return this.stuckOnly;
  }

  remember(facility: IFacilityConfigModel): void {
    this.rememberFacility(facility);
  }
}

describe('ReportScheduleGridBase facility labels', () => {
  const henryFord: IFacilityConfigModel = {
    facilityId: '17150-hfhs',
    facilityName: 'Henry Ford Hospital',
    nhsnOrgId: '17150',
    timeZone: 'America/Detroit',
    scheduledReports: { daily: [], monthly: [], weekly: [] }
  };
  const noOrgId: IFacilityConfigModel = { ...henryFord, facilityId: 'facility-b', nhsnOrgId: null };

  let tenant: jasmine.SpyObj<TenantService>;
  let reports: jasmine.SpyObj<ReportService>;
  let grid: TestGrid;

  function page(records: Partial<IReportSchedule>[]) {
    return of({ records, metadata: { pageNumber: 1, pageSize: 10, totalCount: records.length, totalPages: 1 } });
  }

  beforeEach(() => {
    tenant = jasmine.createSpyObj<TenantService>('TenantService', ['listFacilities']);
    reports = jasmine.createSpyObj<ReportService>('ReportService', ['searchReportSchedules']);

    TestBed.configureTestingModule({
      providers: [
        { provide: TenantService, useValue: tenant },
        { provide: ReportService, useValue: reports },
        { provide: LoadingService, useValue: { isLoading: { next: () => {} } } },
        { provide: AggregationService, useValue: {} },
        { provide: MatDialog, useValue: {} },
        { provide: MatSnackBar, useValue: {} }
      ]
    });

    grid = runInInjectionContext(TestBed.inject(Injector), () => new TestGrid());
  });

  it('labels a facility with an org id as "org id / name", and one without as its facility id', () => {
    expect(ReportScheduleGridBase.labelFor(henryFord)).toBe('17150 / Henry Ford Hospital');
    expect(ReportScheduleGridBase.labelFor({ ...henryFord, facilityName: '' })).toBe('17150');
    expect(ReportScheduleGridBase.labelFor(noOrgId)).toBe('facility-b');
  });

  // LEGLINK-1216: both report lists read these from the base, so neither can show one without the other.
  it('gives both report lists the retention badge and the reason a rerun is blocked', () => {
    expect(grid.retentionLabel('Scrubbed')).toBe('Clinical data removed');
    expect(grid.retentionBadgeClass('PendingDeletion')).toBe('retention-status-pendingDeletion');
    expect(grid.rerunBlockedReason('PendingDeletion')).toBe('This report cannot be rerun: its clinical data is pending deletion.');
    expect(grid.retentionLabel('None')).toBe('');
    expect(grid.rerunBlockedReason(undefined)).toBe('');
  });

  it('labels a facility the page already has without asking Tenant', () => {
    grid.remember(henryFord);

    expect(grid.facilityLabel('17150-hfhs')).toBe('17150 / Henry Ford Hospital');
    expect(tenant.listFacilities).not.toHaveBeenCalled();
  });

  it('looks up each facility on a loaded page once, including deleted ones', () => {
    reports.searchReportSchedules.and.returnValue(page([
      { id: 'r1', facilityId: '17150-hfhs' },
      { id: 'r2', facilityId: '17150-hfhs' },
      { id: 'r3', facilityId: 'facility-b' }
    ]) as never);
    tenant.listFacilities.and.callFake((facilityId: string) =>
      of({ records: [facilityId === '17150-hfhs' ? henryFord : noOrgId], metadata: {} }) as never);

    grid.loadReportSchedules();
    grid.loadReportSchedules();

    expect(tenant.listFacilities).toHaveBeenCalledTimes(2);
    expect(tenant.listFacilities).toHaveBeenCalledWith('17150-hfhs', '', '', '', 'FacilityId', 0, 1, 0, true);
    expect(grid.facilityLabel('17150-hfhs')).toBe('17150 / Henry Ford Hospital');
    expect(grid.facilityLabel('facility-b')).toBe('facility-b');
  });

  it('asks Tenant again on an explicit refresh, so a changed org id shows up', () => {
    reports.searchReportSchedules.and.returnValue(page([{ id: 'r1', facilityId: '17150-hfhs' }]) as never);
    let nhsnOrgId = '17150';
    tenant.listFacilities.and.callFake(() =>
      of({ records: [{ ...henryFord, nhsnOrgId }], metadata: {} }) as never);

    grid.loadReportSchedules();
    nhsnOrgId = '54321';
    grid.onRefresh();

    expect(tenant.listFacilities).toHaveBeenCalledTimes(2);
    expect(grid.facilityLabel('17150-hfhs')).toBe('54321 / Henry Ford Hospital');
  });

  it('falls back to the facility id when Tenant has no such facility or cannot be reached', () => {
    reports.searchReportSchedules.and.returnValue(page([
      { id: 'r1', facilityId: 'gone' },
      { id: 'r2', facilityId: 'unreachable' }
    ]) as never);
    tenant.listFacilities.and.callFake((facilityId: string) =>
      (facilityId === 'gone' ? of({ records: [], metadata: {} }) : throwError(() => new Error('down'))) as never);

    grid.loadReportSchedules();

    expect(grid.facilityLabel('gone')).toBe('gone');
    expect(grid.facilityLabel('unreachable')).toBe('unreachable');
  });

  it('asks for every report unless the page turns the stuck filter on', () => {
    reports.searchReportSchedules.and.returnValue(page([]) as never);

    grid.loadReportSchedules();
    grid.stuckOnly = true;
    grid.loadReportSchedules();

    const stuckArgument = (call: number) => reports.searchReportSchedules.calls.argsFor(call)[14];
    expect(stuckArgument(0)).toBeFalse();
    expect(stuckArgument(1)).toBeTrue();
  });

  // LEGLINK-1945: the Stuck Since column sorts like the other date columns, and sorting keeps the filter.
  it('sorts by Stuck Since in either direction without dropping the stuck filter', () => {
    reports.searchReportSchedules.and.returnValue(page([]) as never);
    grid.stuckOnly = true;
    grid.paginationMetadata.pageNumber = 3;

    grid.onSortChange({ active: 'stuckSince', direction: 'asc' });
    grid.onSortChange({ active: 'stuckSince', direction: 'desc' });

    // sortBy, sortOrder (0 = ascending, 1 = descending), 1-based page number, stuck
    const sortArguments = (call: number) => {
      const args = reports.searchReportSchedules.calls.argsFor(call);
      return [args[8], args[9], args[11], args[14]];
    };
    expect(sortArguments(0)).toEqual(['StuckSince', 0, 1, true]);
    expect(sortArguments(1)).toEqual(['StuckSince', 1, 1, true]);
  });

  // The first search is still on its way when a filter changes and a second one starts.
  it('shows the latest search even when an earlier one answers after it', () => {
    const first = new Subject<unknown>();
    const second = new Subject<unknown>();
    reports.searchReportSchedules.and.returnValues(first as never, second as never);
    tenant.listFacilities.and.returnValue(of({ records: [], metadata: {} }) as never);
    const answer = (id: string) =>
      ({ records: [{ id, facilityId: 'facility-b' }], metadata: { pageNumber: 1, pageSize: 10, totalCount: 1, totalPages: 1 } });

    grid.loadReportSchedules();
    grid.stuckOnly = true;
    grid.loadReportSchedules();
    second.next(answer('stuck-report'));
    first.next(answer('any-report'));

    expect(grid.reportSchedules.map(r => r.id)).toEqual(['stuck-report']);
    expect(first.observed).toBeFalse();
  });

  it('drops a search that is still on its way when the page is left', () => {
    const search = new Subject<unknown>();
    reports.searchReportSchedules.and.returnValue(search as never);

    grid.loadReportSchedules();
    grid.ngOnDestroy();

    expect(search.observed).toBeFalse();
  });

  it('still shows a search that is the only one', () => {
    reports.searchReportSchedules.and.returnValue(page([{ id: 'r1', facilityId: 'facility-b' }]) as never);
    tenant.listFacilities.and.returnValue(of({ records: [], metadata: {} }) as never);

    grid.loadReportSchedules();

    expect(grid.reportSchedules.map(r => r.id)).toEqual(['r1']);
  });
});
