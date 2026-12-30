import { test, expect } from '../support/test';
import { ApiMock } from '../support/api-mock';
import { ReportsDashboardPage } from '../support/pages/reports-dashboard.page';
import { NavPage } from '../support/pages/nav.page';
import { pagedReportSchedules, reportSchedules } from '../fixtures/report-summaries';
import { failedReportEntry, pagedReportEntries } from '../fixtures/report-entries';
import { facilityLookup, facilitySearch, testFacilities } from '../fixtures/facilities';
import { IPagedReportSchedule, IReportSchedule } from '../../src/app/interfaces/report/report-schedule.interface';

const RESTORE_BLOCKED = 'Reports deleted mid flight cannot be restored.';
const RESTORE_NO_STATUS = 'This report has no report status, so it cannot be restored.';
const RERUN_BLOCKED_SCRUBBED = 'This report cannot be rerun: its clinical data has been removed.';
const RERUN_BLOCKED_PENDING = 'This report cannot be rerun: its clinical data is pending deletion.';
const RERUN_BLOCKED_FACILITY_DELETED = 'This report cannot be rerun: its facility has been deleted.';
const RERUN_BLOCKED_FACILITY_MISSING = 'This report cannot be rerun: its facility no longer exists.';

/** A report in one lifecycle status. Pending needs the flag too: it decides between clean up and abort. */
function reportIn(id: string, facilityId: string, reportStatus: string | null, endOfReportPeriodJobHasRun = true): IReportSchedule {
  return { ...reportSchedules[0], id, facilityId, reportStatus, endOfReportPeriodJobHasRun };
}

function deletedReport(id: string, facilityId: string, reportStatus: string | null, endOfReportPeriodJobHasRun = true): IReportSchedule {
  return { ...reportIn(id, facilityId, reportStatus, endOfReportPeriodJobHasRun), isDeleted: true };
}

const SUMMARIES = '/api/aggregate/reports/summaries';

/**
 * The dashboard's own load, the lookup behind the facility autocomplete, and the per-facility search
 * the grid uses to label each facility.
 */
function mockReports(api: ApiMock,
                     paged: IPagedReportSchedule = pagedReportSchedules(),
                     facilities = testFacilities): void {
  api.mock(`GET ${SUMMARIES}`, paged);
  api.mock('GET /api/facility/list', facilityLookup(facilities));
  api.mock('GET /api/facility', facilitySearch(facilities));
}

/** More records than a page, so the paginator has somewhere to go. */
function multiPage(): IPagedReportSchedule {
  return { records: reportSchedules, metadata: { pageSize: 10, pageNumber: 1, totalCount: 109, totalPages: 11 } };
}

/** Params of the most recent summaries request — every filter here refetches server-side. */
function lastQuery(api: ApiMock): URLSearchParams {
  const calls = api.callsTo('GET', SUMMARIES);
  expect(calls.length, 'expected at least one summaries request').toBeGreaterThan(0);
  return new URL(calls[calls.length - 1].url).searchParams;
}

test('renders report schedules from the summaries API', async ({ page, api }) => {
  mockReports(api);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  await expect(reports.rows).toHaveCount(reportSchedules.length);
  await expect(reports.rows.filter({ hasText: 'TestFacility01' })).toContainText(
    'NHSNdQMAcuteCareHospitalInitialPopulation',
  );
  await expect(reports.rows.filter({ hasText: 'TestFacility02' })).toContainText('Monthly');
});

test('labels a facility by its NHSN Org ID and name when it has an org id', async ({ page, api }) => {
  mockReports(api, pagedReportSchedules(), [{ ...testFacilities[0], nhsnOrgId: '17150' }, testFacilities[1]]);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  await expect(reports.rows.filter({ hasText: '17150 / General Hospital One' })).not.toHaveCount(0);
  await expect(reports.rows.filter({ hasText: 'TestFacility02' })).not.toHaveCount(0);
});

test('shows the empty state without errors when there are no reports', async ({ page, api }) => {
  mockReports(api, pagedReportSchedules([]));

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  await expect(reports.rows).toHaveCount(0);
  await expect(reports.emptyState).toBeVisible();
});

test('the initial load asks for the first page, newest first', async ({ page, api }) => {
  mockReports(api);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  const q = lastQuery(api);
  // The component pages from 0 but the API is 1-based — see loadReportSchedules().
  expect(q.get('pageNumber')).toBe('1');
  expect(q.get('pageSize')).toBe('10');
  expect(q.get('sortBy')).toBe('CreateDate');
  expect(q.get('sortOrder')).toBe('1'); // 1 = descending
  expect(q.get('includeDeleted')).toBe('false');
});

test('status is a multi-select and sends one reportStatus parameter per selection', async ({ page, api }) => {
  mockReports(api);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  await reports.statusFilter.click();
  // The filter offers the report's lifecycle statuses.
  await expect(page.getByRole('option')).toHaveText(['Pending', 'Completed', 'Completed (Submission Skipped)', 'Failure', 'Canceled']);
  // The options render as labels ("Completed (Submission Skipped)") but travel as the enum name
  // (CompletedNotSubmitted), so they must be selected by their display text.
  await page.getByRole('option', { name: 'Failure', exact: true }).click();
  await page.getByRole('option', { name: 'Completed (Submission Skipped)', exact: true }).click();
  await page.keyboard.press('Escape');

  // HttpParams.append, not set — repeated keys rather than a comma-joined value.
  await expect.poll(() => lastQuery(api).getAll('reportStatus').sort()).toEqual(['CompletedNotSubmitted', 'Failure']);
  // The older status filter is no longer sent.
  expect(lastQuery(api).getAll('status')).toEqual([]);
});

test('the report id filter debounces into a single request', async ({ page, api }) => {
  mockReports(api);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();
  const before = api.callsTo('GET', SUMMARIES).length;

  const term = reportSchedules[0].id.slice(0, 8);
  await reports.reportIdFilter.pressSequentially(term, { delay: 30 });

  await expect.poll(() => lastQuery(api).get('reportScheduleId')).toBe(term);
  expect(api.callsTo('GET', SUMMARIES).length - before, 'debounce should collapse the keystrokes').toBe(1);
});

test('the reporting period To date is widened to the end of that day', async ({ page, api }) => {
  mockReports(api);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  await reports.periodTo.fill('6/30/2026');
  await reports.periodTo.blur();

  // Picked as local midnight, then pushed to 23:59:59.999 *local* before being serialised as
  // UTC — so the wire value can land on the following calendar day (verified live: selecting
  // 6/30 sent 2026-07-01T03:59:59.999Z from a UTC-4 browser). Asserted through a Date so the
  // check holds in any timezone rather than pinning that ISO string.
  await expect.poll(() => lastQuery(api).get('reportEndDate')).not.toBeNull();
  const end = new Date(lastQuery(api).get('reportEndDate')!);
  expect([end.getFullYear(), end.getMonth(), end.getDate()]).toEqual([2026, 5, 30]); // month is 0-based
  expect([end.getHours(), end.getMinutes(), end.getSeconds(), end.getMilliseconds()]).toEqual([23, 59, 59, 999]);
});

test('sorting maps the column to its API field and returns to the first page', async ({ page, api }) => {
  mockReports(api, { records: reportSchedules, metadata: { pageSize: 10, pageNumber: 2, totalCount: 109, totalPages: 11 } });

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  // Headed "Facility" since it shows the NHSN Org ID and name; it still sorts by the facility id.
  await reports.sortHeader('Facility').click();

  await expect.poll(() => lastQuery(api).get('sortBy')).toBe('FacilityId');
  expect(lastQuery(api).get('sortOrder')).toBe('0'); // first click is ascending
  expect(lastQuery(api).get('pageNumber'), 'sorting resets paging').toBe('1');
});

test('paging requests the next page using 1-based numbering', async ({ page, api }) => {
  mockReports(api, multiPage());

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  await page.getByRole('button', { name: 'Next page' }).click();

  await expect.poll(() => lastQuery(api).get('pageNumber')).toBe('2');
});

test('the chosen page size is remembered across visits', async ({ page, api }) => {
  mockReports(api, multiPage());

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  await reports.setPageSize('25');
  await expect.poll(() => lastQuery(api).get('pageSize')).toBe('25');

  // Persisted under reportsDashboardPageSize and re-read in ngOnInit, so a fresh visit asks
  // for 25 without the user touching the paginator again.
  await reports.goto();
  await expect.poll(() => lastQuery(api).get('pageSize')).toBe('25');
});

test('showing deleted reports refetches with includeDeleted and reveals the Deleted column', async ({ page, api }) => {
  mockReports(api);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();
  await expect(reports.table.getByRole('columnheader', { name: 'Deleted' })).toHaveCount(0);

  await reports.showDeletedCheckbox.check();

  await expect.poll(() => lastQuery(api).get('includeDeleted')).toBe('true');
  await expect(reports.table.getByRole('columnheader', { name: 'Deleted' })).toBeVisible();
});

test('Stuck only refetches with the stuck filter, reveals the Stuck Since column and can be cleared', async ({ page, api }) => {
  const stuck = { ...reportSchedules[1], endOfReportPeriodJobHasRun: true, stuckSince: '2026-07-07T23:59:59Z' };
  mockReports(api, pagedReportSchedules([stuck]));

  const reports = new ReportsDashboardPage(page);
  await reports.goto();
  await expect.poll(() => lastQuery(api).get('stuck')).toBeNull();
  await expect(reports.table.getByRole('columnheader', { name: 'Stuck Since' })).toHaveCount(0);

  await reports.stuckOnlyCheckbox.check();

  await expect.poll(() => lastQuery(api).get('stuck')).toBe('true');
  await expect(reports.table.getByRole('columnheader', { name: 'Stuck Since' })).toBeVisible();
  // The address carries the filter, so the list of stuck reports can be bookmarked or shared.
  await expect(page).toHaveURL(/\/reports\?stuck=true$/);

  await reports.clearFiltersButton.click();

  await expect.poll(() => lastQuery(api).get('stuck')).toBeNull();
  await expect(reports.stuckOnlyCheckbox).not.toBeChecked();
  await expect(reports.table.getByRole('columnheader', { name: 'Stuck Since' })).toHaveCount(0);
  await expect(page).toHaveURL(/\/reports$/);
});

// A deleted report is never stuck, so the two filters cannot both apply.
test('Stuck only clears and disables Show deleted', async ({ page, api }) => {
  mockReports(api);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();
  await reports.showDeletedCheckbox.check();
  await expect.poll(() => lastQuery(api).get('includeDeleted')).toBe('true');

  await reports.stuckOnlyCheckbox.check();

  await expect.poll(() => lastQuery(api).get('stuck')).toBe('true');
  expect(lastQuery(api).get('includeDeleted')).toBe('false');
  await expect(reports.showDeletedCheckbox).not.toBeChecked();
  await expect(reports.showDeletedCheckbox).toBeDisabled();
  await expect(reports.table.getByRole('columnheader', { name: 'Deleted' })).toHaveCount(0);

  await reports.stuckOnlyCheckbox.uncheck();

  await expect.poll(() => lastQuery(api).get('stuck')).toBeNull();
  await expect(reports.showDeletedCheckbox).toBeEnabled();
  await expect(reports.showDeletedCheckbox).not.toBeChecked();
});

test('opening the stuck list by its address loads it once, already filtered', async ({ page, api }) => {
  mockReports(api);

  await page.goto('/reports?stuck=true');
  const reports = new ReportsDashboardPage(page);
  await reports.header.waitFor();

  await expect(reports.stuckOnlyCheckbox).toBeChecked();
  await expect(reports.rows).toHaveCount(reportSchedules.length);
  const calls = api.callsTo('GET', SUMMARIES);
  expect(calls).toHaveLength(1);
  expect(new URL(calls[0].url).searchParams.get('stuck')).toBe('true');
});

// Angular keeps the screen when only the query string changes, so the filter has to follow the address.
test('going to Reports from the stuck list shows every report again', async ({ page, api }) => {
  mockReports(api);

  await page.goto('/reports?stuck=true');
  const reports = new ReportsDashboardPage(page);
  await reports.header.waitFor();
  await expect(reports.stuckOnlyCheckbox).toBeChecked();

  await new NavPage(page).clickNav('Reports');

  await expect(page).toHaveURL(/\/reports$/);
  await expect(reports.stuckOnlyCheckbox).not.toBeChecked();
  await expect.poll(() => lastQuery(api).get('stuck')).toBeNull();
  await expect(reports.table.getByRole('columnheader', { name: 'Stuck Since' })).toHaveCount(0);
});

test('ticking Stuck only loads the list once', async ({ page, api }) => {
  mockReports(api);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();
  await expect(reports.rows).toHaveCount(reportSchedules.length);
  const before = api.callsTo('GET', SUMMARIES).length;

  await reports.stuckOnlyCheckbox.check();

  await expect(page).toHaveURL(/\/reports\?stuck=true$/);
  await expect.poll(() => lastQuery(api).get('stuck')).toBe('true');
  expect(api.callsTo('GET', SUMMARIES).length - before).toBe(1);
});

// LEGLINK-1945: Stuck Since sorts like the other date columns.
test('Stuck Since sorts in both directions and keeps the stuck filter', async ({ page, api }) => {
  mockReports(api, { records: reportSchedules, metadata: { pageSize: 10, pageNumber: 2, totalCount: 109, totalPages: 11 } });

  await page.goto('/reports?stuck=true');
  const reports = new ReportsDashboardPage(page);
  await reports.header.waitFor();
  const stuckSince = reports.table.getByRole('columnheader', { name: 'Stuck Since' });

  await reports.sortHeader('Stuck Since').click();

  await expect.poll(() => lastQuery(api).get('sortBy')).toBe('StuckSince');
  expect(lastQuery(api).get('sortOrder')).toBe('0'); // first click is ascending: stuck the longest first
  expect(lastQuery(api).get('stuck')).toBe('true');
  expect(lastQuery(api).get('pageNumber'), 'sorting resets paging').toBe('1');
  await expect(stuckSince).toHaveAttribute('aria-sort', 'ascending');

  await reports.sortHeader('Stuck Since').click();

  await expect.poll(() => lastQuery(api).get('sortOrder')).toBe('1'); // most recently stuck first
  expect(lastQuery(api).get('sortBy')).toBe('StuckSince');
  expect(lastQuery(api).get('stuck')).toBe('true');
  await expect(stuckSince).toHaveAttribute('aria-sort', 'descending');
  await expect(page).toHaveURL(/\/reports\?stuck=true$/);
});

// The Stuck Since column goes away with the filter, and a list cannot stay ordered by a date nobody can see.
test('leaving the stuck list returns a list sorted by Stuck Since to the default order', async ({ page, api }) => {
  mockReports(api);

  await page.goto('/reports?stuck=true');
  const reports = new ReportsDashboardPage(page);
  await reports.header.waitFor();
  await reports.sortHeader('Stuck Since').click();
  await expect.poll(() => lastQuery(api).get('sortBy')).toBe('StuckSince');
  const before = api.callsTo('GET', SUMMARIES).length;

  await reports.stuckOnlyCheckbox.uncheck();

  await expect.poll(() => lastQuery(api).get('stuck')).toBeNull();
  expect(lastQuery(api).get('sortBy')).toBe('CreateDate');
  expect(lastQuery(api).get('sortOrder')).toBe('1'); // 1 = descending
  expect(api.callsTo('GET', SUMMARIES).length - before, 'the list loads once').toBe(1);

  // Back on the stuck list, the column does not claim a sort that is no longer applied.
  await reports.stuckOnlyCheckbox.check();

  await expect.poll(() => lastQuery(api).get('stuck')).toBe('true');
  expect(lastQuery(api).get('sortBy')).toBe('CreateDate');
  await expect(reports.table.getByRole('columnheader', { name: 'Stuck Since' })).toHaveAttribute('aria-sort', 'none');
});

test('Clear All Filters shows only while filters are active and resets the query', async ({ page, api }) => {
  mockReports(api);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();
  await expect(reports.clearFiltersButton).toHaveCount(0);

  await reports.frequencyFilter.click();
  await page.getByRole('option', { name: 'Monthly', exact: true }).click();
  await expect.poll(() => lastQuery(api).get('frequency')).toBe('Monthly');
  await expect(reports.clearFiltersButton).toBeVisible();

  await reports.clearFiltersButton.click();

  await expect.poll(() => lastQuery(api).get('frequency')).toBeNull();
  await expect(reports.clearFiltersButton).toHaveCount(0);
});

// LEGLINK-1236: the buttons follow the report's lifecycle status (interfaces/report/report-status.ts), and
// nothing reads the older status. Pending alone does not decide: the end-of-period flag does.
test('row actions follow the report status', async ({ page, api }) => {
  const rows: { report: IReportSchedule; label: string; periodOpen?: boolean; rerun: boolean; abort: boolean; cleanUp: boolean }[] = [
    { report: reportIn('aaaaaaaa-0000-0000-0000-000000000041', 'ActPeriodOpen', 'Pending', false), label: 'Pending', periodOpen: true, rerun: false, abort: false, cleanUp: true },
    { report: reportIn('aaaaaaaa-0000-0000-0000-000000000042', 'ActInProgress', 'Pending', true), label: 'Pending', rerun: false, abort: true, cleanUp: false },
    { report: reportIn('aaaaaaaa-0000-0000-0000-000000000043', 'ActCompleted', 'Completed'), label: 'Completed', rerun: true, abort: false, cleanUp: true },
    { report: reportIn('aaaaaaaa-0000-0000-0000-000000000044', 'ActSkipped', 'CompletedNotSubmitted'), label: 'Completed (Submission Skipped)', rerun: true, abort: false, cleanUp: true },
    { report: reportIn('aaaaaaaa-0000-0000-0000-000000000045', 'ActFailure', 'Failure'), label: 'Failure', rerun: true, abort: false, cleanUp: true },
    // A report from before the status existed, not yet backfilled: nothing is assumed about it.
    { report: reportIn('aaaaaaaa-0000-0000-0000-000000000046', 'ActNoStatus', null), label: 'Not recorded', rerun: false, abort: false, cleanUp: false },
  ];
  const facilities = rows.map(r => ({ ...testFacilities[1], facilityId: r.report.facilityId }));
  mockReports(api, pagedReportSchedules(rows.map(r => r.report)), facilities);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  for (const expected of rows) {
    const row = reports.rows.filter({ hasText: expected.report.facilityId });
    await expect(row.getByTestId('report-status'), expected.report.facilityId).toHaveText(expected.label);
    await expect(row.getByTestId('reporting-period-open'), expected.report.facilityId).toHaveCount(expected.periodOpen ? 1 : 0);
    await expect(row.getByRole('button', { name: /Rerun/ }), expected.report.facilityId).toHaveCount(expected.rerun ? 1 : 0);
    await expect(row.getByRole('button', { name: 'Abort' }), expected.report.facilityId).toHaveCount(expected.abort ? 1 : 0);
    await expect(row.getByRole('button', { name: 'Clean up this report' }), expected.report.facilityId).toHaveCount(expected.cleanUp ? 1 : 0);
  }
  await expect(reports.rows.filter({ hasText: 'ActPeriodOpen' }).getByTestId('reporting-period-open')).toHaveText('Reporting period open');
  // The report without a status has no control at all.
  await expect(reports.rows.filter({ hasText: 'ActNoStatus' }).getByRole('button')).toHaveCount(0);
});

test('soft deleting a report confirms first, then refetches the list', async ({ page, api }) => {
  mockReports(api);
  const target = reportSchedules[0]; // Completed, so it has a delete button
  api.mock(`DELETE /api/aggregate/reports/${target.id}`, { status: 204 });

  const reports = new ReportsDashboardPage(page);
  await reports.goto();
  const before = api.callsTo('GET', SUMMARIES).length;

  await reports.rows.filter({ hasText: target.facilityId }).getByRole('button', { name: 'Clean up this report' }).click();

  const dialog = page.getByRole('dialog');
  // Whatever can be cleaned up can be restored, so the dialog always says so.
  await expect(dialog).toContainText('Remove this report and its associated acquisition logs? It can be restored later.');
  await dialog.getByRole('button', { name: 'Clean up', exact: true }).click();

  // Poll rather than reading the log straight after the click — the DELETE is in flight and
  // a synchronous read races it.
  await expect.poll(() => api.callsTo('DELETE', `/api/aggregate/reports/${target.id}`).length).toBe(1);
  await expect.poll(() => api.callsTo('GET', SUMMARIES).length).toBeGreaterThan(before);
});

test('a report that is still running cannot be deleted and says so', async ({ page, api }) => {
  mockReports(api);
  const target = reportSchedules[0];
  api.mock(`DELETE /api/aggregate/reports/${target.id}`, {
    status: 409,
    json: { detail: 'Report is currently in progress.' },
  });

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  await reports.rows.filter({ hasText: target.facilityId }).getByRole('button', { name: 'Clean up this report' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Clean up', exact: true }).click();

  // 409 is special-cased into its own title rather than the generic failure message.
  const alert = page.getByRole('dialog');
  await expect(alert).toContainText('Report In Progress');
  await expect(alert).toContainText('Report is currently in progress.');
});

// A report that is cleaned up keeps the status it had reached, and can come back. An aborted report is
// Canceled, and cannot.
test('restore is enabled for every deleted report except one deleted mid flight', async ({ page, api }) => {
  const scheduled = deletedReport('aaaaaaaa-0000-0000-0000-000000000011', 'RestoreScheduled', 'Pending', false);
  const completed = deletedReport('aaaaaaaa-0000-0000-0000-000000000012', 'RestoreCompleted', 'Completed');
  const aborted = deletedReport('aaaaaaaa-0000-0000-0000-000000000013', 'RestoreAborted', 'Canceled');
  // Aborted before Canceled was stored: still Pending with its end-of-period job run.
  const abortedEarlier = deletedReport('aaaaaaaa-0000-0000-0000-000000000014', 'RestoreEarlierAbort', 'Pending', true);
  // LEGLINK-2214: a report that finished without submission was never mid flight.
  const skipped = deletedReport('aaaaaaaa-0000-0000-0000-000000000015', 'RestoreSkipped', 'CompletedNotSubmitted');
  const failure = deletedReport('aaaaaaaa-0000-0000-0000-000000000016', 'RestoreFailure', 'Failure');
  const noStatus = deletedReport('aaaaaaaa-0000-0000-0000-000000000017', 'RestoreNoStatus', null);
  mockReports(api, pagedReportSchedules([scheduled, completed, aborted, abortedEarlier, skipped, failure, noStatus]));

  const reports = new ReportsDashboardPage(page);
  await reports.goto();
  await reports.showDeletedCheckbox.check();

  const scheduledRow = reports.rows.filter({ hasText: 'RestoreScheduled' });
  for (const facility of ['RestoreScheduled', 'RestoreCompleted', 'RestoreSkipped', 'RestoreFailure']) {
    await expect(reports.rows.filter({ hasText: facility }).getByRole('button', { name: 'Restore this report' }), facility).toBeEnabled();
  }
  // A deleted report keeps its own status on the row: it is not shown as Canceled.
  await expect(reports.rows.filter({ hasText: 'RestoreSkipped' }).getByTestId('report-status')).toHaveText('Completed (Submission Skipped)');
  // A deleted report is no longer waiting for its period, and has nothing to abort or clean up.
  await expect(scheduledRow.getByTestId('reporting-period-open')).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Abort' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Clean up this report' })).toHaveCount(0);

  await expect(reports.rows.filter({ hasText: 'RestoreAborted' }).getByTestId('report-status')).toHaveText('Canceled');
  await expect(reports.rows.filter({ hasText: 'RestoreAborted' }).getByRole('button', { name: RESTORE_BLOCKED })).toBeDisabled();
  await expect(reports.rows.filter({ hasText: 'RestoreEarlierAbort' }).getByRole('button', { name: RESTORE_BLOCKED })).toBeDisabled();
  await expect(reports.rows.filter({ hasText: 'RestoreNoStatus' }).getByRole('button', { name: RESTORE_NO_STATUS })).toBeDisabled();

  // The button itself is disabled, so the reason is a tooltip on the wrapper around it.
  // The wrapper is in the tab order so a keyboard user can focus that reason.
  const blocked = reports.rows.filter({ hasText: 'RestoreAborted' }).getByRole('button', { name: RESTORE_BLOCKED });
  const blockedWrapper = blocked.locator('xpath=..');
  await expect(blockedWrapper).toHaveAttribute('tabindex', '0');
  await expect(blockedWrapper).toHaveAttribute('aria-label', RESTORE_BLOCKED);
  await blockedWrapper.hover();
  await expect(page.locator('.mat-mdc-tooltip-surface')).toHaveText(RESTORE_BLOCKED);
  await page.locator('body').hover({ position: { x: 1, y: 1 } });
  await expect(page.locator('.mat-mdc-tooltip-surface')).toHaveCount(0);
  // Material shows this tooltip on keyboard focus only, so step away and tab back.
  await blockedWrapper.focus();
  await page.keyboard.press('Shift+Tab');
  await page.keyboard.press('Tab');
  await expect(blockedWrapper).toBeFocused();
  await expect(page.locator('.mat-mdc-tooltip-surface')).toHaveText(RESTORE_BLOCKED);
  await expect(scheduledRow.getByRole('button', { name: 'Restore this report' }).locator('xpath=..')).not.toHaveAttribute('tabindex');

  await scheduledRow.getByRole('button', { name: 'Restore this report' }).click();
  await expect(page.getByRole('dialog')).toContainText('Are you sure you want to restore this report');
  await page.getByRole('button', { name: 'Cancel' }).click();
  expect(api.callsTo('PATCH', `/api/aggregate/reports/${scheduled.id}/restore`)).toHaveLength(0);
});

// LEGLINK-1216: the report stays in the list with its status; only its clinical data is going or gone.
test('a report whose clinical data is going or gone says so and cannot be rerun', async ({ page, api }) => {
  const scrubbed: IReportSchedule = { ...reportSchedules[0], id: 'aaaaaaaa-0000-0000-0000-000000000031', facilityId: 'RetentionScrubbed', retentionStatus: 'Scrubbed' };
  const pending: IReportSchedule = { ...reportSchedules[0], id: 'aaaaaaaa-0000-0000-0000-000000000032', facilityId: 'RetentionPending', retentionStatus: 'PendingDeletion' };
  const untouched: IReportSchedule = { ...reportSchedules[0], id: 'aaaaaaaa-0000-0000-0000-000000000033', facilityId: 'RetentionNone', retentionStatus: 'None' };
  // Tenant has all three facilities, so only the clinical data stands in the way of a rerun.
  const facilities = [scrubbed, pending, untouched].map(r => ({ ...testFacilities[1], facilityId: r.facilityId }));
  mockReports(api, pagedReportSchedules([scrubbed, pending, untouched]), facilities);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  const scrubbedRow = reports.rows.filter({ hasText: 'RetentionScrubbed' });
  const pendingRow = reports.rows.filter({ hasText: 'RetentionPending' });
  const untouchedRow = reports.rows.filter({ hasText: 'RetentionNone' });

  // The report status is still there, with the retention badge beside it.
  await expect(scrubbedRow.getByTestId('report-status')).toHaveText('Completed');
  await expect(scrubbedRow.getByTestId('retention-status')).toHaveText('Clinical data removed');
  await expect(pendingRow.getByTestId('retention-status')).toHaveText('Clinical data pending deletion');
  await expect(untouchedRow.getByTestId('retention-status')).toHaveCount(0);

  await expect(scrubbedRow.getByRole('button', { name: RERUN_BLOCKED_SCRUBBED })).toBeDisabled();
  await expect(pendingRow.getByRole('button', { name: RERUN_BLOCKED_PENDING })).toBeDisabled();
  await expect(untouchedRow.getByRole('button', { name: /Rerun/ })).toBeEnabled();
  await expect(untouchedRow.getByTestId('rerun-control')).not.toHaveAttribute('tabindex');

  // The button is disabled, so the reason is on the wrapper, which a keyboard user can focus.
  const wrapper = scrubbedRow.getByTestId('rerun-control');
  await expect(wrapper).toHaveAttribute('tabindex', '0');
  await expect(wrapper).toHaveAttribute('aria-label', RERUN_BLOCKED_SCRUBBED);
  await wrapper.hover();
  await expect(page.locator('.mat-mdc-tooltip-surface')).toHaveText(RERUN_BLOCKED_SCRUBBED);
});

// A report restored on its own is no longer deleted, while its facility still is. Tenant refuses the rerun
// with a 404, so the grid does not offer it.
test('a report whose facility is deleted or gone says so and cannot be rerun', async ({ page, api }) => {
  const underDeleted: IReportSchedule = { ...reportSchedules[0], id: 'aaaaaaaa-0000-0000-0000-000000000051', facilityId: 'FacilityDeleted', isDeleted: false };
  const underMissing: IReportSchedule = { ...reportSchedules[0], id: 'aaaaaaaa-0000-0000-0000-000000000052', facilityId: 'FacilityMissing', isDeleted: false };
  const underLive: IReportSchedule = { ...reportSchedules[0], id: 'aaaaaaaa-0000-0000-0000-000000000053', facilityId: 'FacilityLive', isDeleted: false };
  mockReports(api, pagedReportSchedules([underDeleted, underMissing, underLive]), [
    { ...testFacilities[1], facilityId: 'FacilityDeleted', isDeleted: true },
    { ...testFacilities[1], facilityId: 'FacilityLive' },
  ]);

  const reports = new ReportsDashboardPage(page);
  await reports.goto();

  const deletedRow = reports.rows.filter({ hasText: 'FacilityDeleted' });
  const missingRow = reports.rows.filter({ hasText: 'FacilityMissing' });
  const liveRow = reports.rows.filter({ hasText: 'FacilityLive' });

  await expect(deletedRow.getByRole('button', { name: RERUN_BLOCKED_FACILITY_DELETED })).toBeDisabled();
  await expect(missingRow.getByRole('button', { name: RERUN_BLOCKED_FACILITY_MISSING })).toBeDisabled();
  await expect(liveRow.getByRole('button', { name: /Rerun/ })).toBeEnabled();
  await expect(liveRow.getByTestId('rerun-control')).not.toHaveAttribute('tabindex');

  // The button is disabled, so the reason is on the wrapper, which a keyboard user can focus.
  const wrapper = deletedRow.getByTestId('rerun-control');
  await expect(wrapper).toHaveAttribute('tabindex', '0');
  await expect(wrapper).toHaveAttribute('aria-label', RERUN_BLOCKED_FACILITY_DELETED);
  await wrapper.hover();
  await expect(page.locator('.mat-mdc-tooltip-surface')).toHaveText(RERUN_BLOCKED_FACILITY_DELETED);
});

// LEGLINK-1236: a report whose patients failed says so on the list, without anyone opening it.
test.describe('critical reporting issues', () => {
  const ENTRIES = '/api/entries/search';
  const [healthy, troubled] = reportSchedules;

  function mockReportsWithFailures(api: ApiMock, changes: Partial<IReportSchedule> = {}): void {
    mockReports(api, pagedReportSchedules([
      { ...healthy, failedPatientCount: 0 },
      { ...troubled, failedPatientCount: 3, ...changes },
    ]));
  }

  test('only a report with failed patients shows the indicator, beside its own status', async ({ page, api }) => {
    mockReportsWithFailures(api);

    const reports = new ReportsDashboardPage(page);
    await reports.goto();

    const indicator = reports.criticalReportingIssues(reports.rows.filter({ hasText: troubled.id }));
    await expect(indicator).toHaveText('3 failed patients');
    await expect(indicator).toHaveAccessibleName('Critical reporting issues: 3 failed patients. View the errors.');
    await expect(indicator).toHaveCSS('background-color', 'rgb(185, 28, 28)');
    // It is an extra signal: the report's status is still there.
    await expect(reports.rows.filter({ hasText: troubled.id }).getByTestId('report-status')).toHaveText('Pending');
    await expect(reports.criticalReportingIssues(reports.rows.filter({ hasText: healthy.id }))).toHaveCount(0);
    await expect(page.getByTestId('critical-reporting-issues')).toHaveCount(1);
    // Nothing is asked about the patients until the indicator is used.
    expect(api.callsTo('GET', ENTRIES)).toEqual([]);
  });

  // A BFF or Report service that predates the count leaves it out; that must not read as a problem, or as none.
  test('a list that does not carry the count shows no indicator', async ({ page, api }) => {
    mockReports(api);

    const reports = new ReportsDashboardPage(page);
    await reports.goto();

    await expect(reports.rows).toHaveCount(reportSchedules.length);
    await expect(page.getByTestId('critical-reporting-issues')).toHaveCount(0);
  });

  test('a deleted report shows no indicator, since it cannot be opened', async ({ page, api }) => {
    mockReportsWithFailures(api, { isDeleted: true });

    const reports = new ReportsDashboardPage(page);
    await reports.goto();

    await expect(reports.rows).toHaveCount(2);
    await expect(page.getByTestId('critical-reporting-issues')).toHaveCount(0);
  });

  test('the indicator opens the failed patients with their errors, and leads to them in the report', async ({ page, api }) => {
    mockReportsWithFailures(api);
    // More failed than one page of the dialog holds, as after an outage.
    api.mock(`GET ${ENTRIES}`, pagedReportEntries([
      failedReportEntry('patient-1', 'InitialAcquisition failed: 503 from the EHR'),
      failedReportEntry('patient-2', 'Evaluation failed: library not found'),
    ], 40));

    const reports = new ReportsDashboardPage(page);
    await reports.goto();
    await reports.criticalReportingIssues(reports.rows.filter({ hasText: troubled.id })).click();

    const dialog = page.getByRole('dialog');
    await expect(dialog).toContainText('Critical Reporting Issues');
    await expect(dialog).toContainText(troubled.id);
    await expect(dialog.getByTestId('failed-patient')).toHaveCount(2);
    await expect(dialog.getByTestId('failed-patient').first()).toContainText('patient-1');
    await expect(dialog.getByTestId('failed-patient-error').first()).toHaveText('InitialAcquisition failed: 503 from the EHR');
    await expect(dialog.getByTestId('failed-patient-error').nth(1)).toHaveText('Evaluation failed: library not found');
    await expect(dialog.getByTestId('failed-patients-truncated')).toHaveText('Showing the first 2 of 40 failed patients.');

    const asked = new URL(api.callsTo('GET', ENTRIES)[0].url).searchParams;
    expect(asked.get('reportScheduleId')).toBe(troubled.id);
    expect(asked.get('facilityId')).toBe(troubled.facilityId);
    expect(asked.getAll('patientReportingStatuses')).toEqual(['Failed']);

    // The report view makes its own three requests once the link is followed.
    api.mock(`GET ${SUMMARIES}/${troubled.id}`, troubled);
    api.mock(`GET /api/entries/schedules/${troubled.id}/summary`, {
      reportTypeCounts: {}, reportingStatusCounts: {}, submissionStatusCounts: {}, patientReportingStatusCounts: { Failed: 40 },
    });
    await dialog.getByTestId('view-failed-patients-in-report').click();

    await expect(page).toHaveURL(`/tenant/facility/${troubled.facilityId}/report/${troubled.id}?reportingStatus=Failed`);
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(page.getByRole('combobox', { name: 'Reporting Status' })).toContainText('Failed');
    await expect(page.getByTestId('critical-reporting-issues')).toHaveText('40 failed patients');
  });

  test('the dialog says when the failed patients cannot be loaded, and loads them on retry', async ({ page, api }) => {
    mockReportsWithFailures(api);
    api.mock(`GET ${ENTRIES}`, { status: 503, json: { title: 'Service Unavailable', detail: 'Report is restarting.' } });

    const reports = new ReportsDashboardPage(page);
    await reports.goto();
    await reports.criticalReportingIssues(reports.rows.filter({ hasText: troubled.id })).click();

    const dialog = page.getByRole('dialog');
    await expect(dialog.getByRole('alert')).toContainText('The failed patients could not be loaded.');
    await expect(dialog.getByTestId('failed-patient')).toHaveCount(0);

    api.mock(`GET ${ENTRIES}`, pagedReportEntries([failedReportEntry('patient-1', 'Query timed out')]));
    await dialog.getByRole('button', { name: 'Retry loading the failed patients' }).click();

    await expect(dialog.getByTestId('failed-patient')).toHaveCount(1);
    await expect(dialog.getByRole('alert')).toHaveCount(0);
  });
});
