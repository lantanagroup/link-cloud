import { test, expect } from '../support/test';
import { NavPage } from '../support/pages/nav.page';
import { ReportsDashboardPage } from '../support/pages/reports-dashboard.page';
import { pagedReportSchedules, reportSchedules, stuckReportCount } from '../fixtures/report-summaries';
import { facilityLookup, facilitySearch, testFacilities } from '../fixtures/facilities';

const SUMMARIES = '/api/aggregate/reports/summaries';

test('dashboard renders the shell and asks only for the stuck report count', async ({ page, api }) => {
  await page.goto('/dashboard');
  const nav = new NavPage(page);
  await nav.expectShellVisible();

  // The nav bar asks for the DMRP status and AdminDashboardComponent asks how many reports are
  // stuck. Anything else means a regression (or a fixture gap elsewhere).
  await expect
    .poll(() => api.calls.map((c) => `${c.method} ${new URL(c.url).pathname}`).sort())
    .toEqual(['GET /api/aggregate/reports/summaries', 'GET /api/dmrp/dmrp-status']);
  expect(api.unmatched).toHaveLength(0);

  // One record is enough: the count is the total in the paging metadata.
  const query = new URL(api.callsTo('GET', SUMMARIES)[0].url).searchParams;
  expect(query.get('stuck')).toBe('true');
  expect(query.get('pageSize')).toBe('1');

  await expect(page.getByTestId('stuck-reports-warning')).toHaveCount(0);
});

test('warns how many reports are stuck and links to the list of them', async ({ page, api }) => {
  const stuck = { ...reportSchedules[1], endOfReportPeriodJobHasRun: true, stuckSince: '2026-07-07T23:59:59Z' };
  api.mock(`GET ${SUMMARIES}`, async (route) => {
    const onDashboard = new URL(route.request().url()).searchParams.get('pageSize') === '1';
    await route.fulfill({ status: 200, json: onDashboard ? stuckReportCount(3) : pagedReportSchedules([stuck]) });
  });
  api.mock('GET /api/facility/list', facilityLookup(testFacilities));
  api.mock('GET /api/facility', facilitySearch(testFacilities));

  await page.goto('/dashboard');

  const warning = page.getByTestId('stuck-reports-warning');
  await expect(warning).toBeVisible();
  await expect(warning).toHaveAttribute('role', 'status');
  await expect(page.getByTestId('stuck-reports-count')).toHaveText('3 reports are stuck.');

  await page.getByTestId('stuck-reports-link').click();

  // The Reports screen opens already filtered to the stuck reports, with the date each became stuck.
  await page.waitForURL('**/reports?stuck=true');
  const reports = new ReportsDashboardPage(page);
  await expect(reports.stuckOnlyCheckbox).toBeChecked();
  await expect(reports.rows).toHaveCount(1);
  await expect(reports.table.getByRole('columnheader', { name: 'Stuck Since' })).toBeVisible();
  const listCalls = api.callsTo('GET', SUMMARIES).filter((c) => new URL(c.url).searchParams.get('pageSize') !== '1');
  expect(listCalls.length).toBeGreaterThan(0);
  for (const call of listCalls) {
    expect(new URL(call.url).searchParams.get('stuck')).toBe('true');
  }
});

test('says "1 report is stuck" for a single report', async ({ page, api }) => {
  api.mock(`GET ${SUMMARIES}`, stuckReportCount(1));

  await page.goto('/dashboard');

  await expect(page.getByTestId('stuck-reports-count')).toHaveText('1 report is stuck.');
});

test('shows no warning and no error when the stuck report count cannot be read', async ({ page, api }) => {
  api.mock(`GET ${SUMMARIES}`, { status: 500, json: { title: 'Internal Server Error' } });

  await page.goto('/dashboard');
  await new NavPage(page).expectShellVisible();
  await expect.poll(() => api.callsTo('GET', SUMMARIES).length).toBe(1);

  await expect(page.getByTestId('stuck-reports-warning')).toHaveCount(0);
  await expect(page.locator('.toast-error')).toHaveCount(0);
});

test('top-level nav links route to their screens', async ({ page, api }) => {
  // /tenant loads the paged facility list AND the autocomplete lookup on arrival.
  api.mock('GET /api/facility', { records: [], metadata: { totalCount: 0, pageNumber: 1, pageSize: 10 } });
  api.mock('GET /api/facility/list', {});

  await page.goto('/dashboard');
  const nav = new NavPage(page);
  await nav.clickNav('Tenants');
  await page.waitForURL('**/tenant');
  await nav.clickNav('Home');
  await page.waitForURL('**/dashboard');
});

test.describe('the built-in stuck count answer', () => {
  // The stuck list is left without a fixture on purpose, which fails its load and logs the error.
  test.use({ allowUnmatchedApi: true, allowConsoleErrors: true });

  test('does not answer the stuck list, so a test that forgets its fixture still fails', async ({ page, api }) => {
    await page.goto('/reports?stuck=true');
    await new ReportsDashboardPage(page).header.waitFor();

    await expect
      .poll(() => api.unmatched.map((c) => new URL(c.url)).filter((u) => u.pathname === SUMMARIES).length)
      .toBeGreaterThan(0);
    const unanswered = api.unmatched.map((c) => new URL(c.url)).filter((u) => u.pathname === SUMMARIES);
    for (const url of unanswered) {
      expect(url.searchParams.get('stuck')).toBe('true');
      expect(url.searchParams.get('pageSize')).not.toBe('1');
    }
  });
});
