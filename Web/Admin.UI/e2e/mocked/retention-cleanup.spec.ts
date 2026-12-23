import { test, expect } from '../support/test';
import { ApiMock } from '../support/api-mock';
import { NavPage } from '../support/pages/nav.page';
import { RetentionCleanupPage } from '../support/pages/retention-cleanup.page';
import {
  abandonedRunDetail,
  FAILED_FACILITY,
  FAILED_REPORT,
  failedRun,
  failedRunDetail,
  pagedRetentionRuns,
  partialRun,
  partialRunDetail,
  nothingEligible,
  retentionRuns,
  retentionSettings,
  severalCleanupsDetail,
  singleReportRun,
  startedRun
} from '../fixtures/retention-runs';

const RUNS = '/api/report/retention-runs';
const SETTINGS = '/api/report/retention-settings';

/** Params of the most recent history request. */
function lastQuery(api: ApiMock): URLSearchParams {
  const calls = api.callsTo('GET', RUNS);
  expect(calls.length, 'expected at least one history request').toBeGreaterThan(0);

  return new URL(calls[calls.length - 1].url).searchParams;
}

// Times are shown in the browser's time zone.
test.use({ timezoneId: 'America/New_York', locale: 'en-US' });

test.describe('history', () => {
  test('is reached from the System menu and lists every run', async ({ page, api }) => {
    api.mock(`GET ${RUNS}`, pagedRetentionRuns());
    const nav = new NavPage(page);
    const retention = new RetentionCleanupPage(page);

    await page.goto('/dashboard');
    await nav.navItem('System').hover();
    await nav.dropdownLink('System', 'Retention Cleanup').click();

    await expect(page).toHaveURL(/\/retention-cleanup$/);
    await expect(retention.rows).toHaveCount(retentionRuns.length);
    expect(lastQuery(api).get('pageNumber')).toBe('1');
    expect(lastQuery(api).get('pageSize')).toBe('10');
  });

  test('shows the times, window, trigger, report count and status of a run', async ({ page, api }) => {
    api.mock(`GET ${RUNS}`, pagedRetentionRuns());
    const retention = new RetentionCleanupPage(page);
    await retention.goto();

    const cells = retention.rows.nth(1).locator('td');

    await expect(cells).toHaveText([
      /Dec 18, 2026, 2:00:00\sAM/,
      /Dec 18, 2026, 2:04:00\sAM/,
      '3 months',
      'Scheduled',
      '3',
      'Completed'
    ]);
  });

  test('makes failures stand out, and says when a run with a failure still works', async ({ page, api }) => {
    api.mock(`GET ${RUNS}`, pagedRetentionRuns());
    const retention = new RetentionCleanupPage(page);
    await retention.goto();
    const [inProgress, completed, activePartial, partial, failed] =
      [0, 1, 2, 3, 4].map(index => retention.rows.nth(index));

    await expect(inProgress.locator('td').nth(1)).toHaveText('In progress');
    await expect(inProgress).not.toContainText('still running');
    await expect(completed.locator('fa-icon')).toHaveCount(0);

    await expect(activePartial.locator('td').nth(1)).toHaveText('In progress');
    await expect(activePartial.locator('td').last()).toContainText('Partly failed');
    await expect(activePartial.locator('td').last()).toContainText('still running');

    await expect(partial.locator('td').nth(1)).toHaveText('Not completed');
    await expect(partial.locator('td').nth(2)).toHaveText('90 days');
    await expect(partial.locator('td').nth(3)).toContainText('Requested by Test Admin');
    await expect(partial.locator('.retention-run-status-partial fa-icon')).toBeVisible();
    await expect(partial).not.toContainText('still running');

    await expect(failed.locator('.retention-run-status-failed fa-icon')).toBeVisible();
  });

  test('says that no window applies to a run for one report', async ({ page, api }) => {
    api.mock(`GET ${RUNS}`, pagedRetentionRuns([singleReportRun]));
    const retention = new RetentionCleanupPage(page);
    await retention.goto();

    const cells = retention.rows.first().locator('td');

    await expect(cells.nth(2)).toHaveText('Not applicable');
    await expect(cells.nth(3)).toContainText('Single report by Test Admin');
  });

  test('asks for the next page, and Refresh asks for the same page again', async ({ page, api }) => {
    api.mock(`GET ${RUNS}`, pagedRetentionRuns(retentionRuns, 25));
    const retention = new RetentionCleanupPage(page);
    await retention.goto();

    await page.getByRole('button', { name: 'Next page' }).click();
    await expect.poll(() => lastQuery(api).get('pageNumber')).toBe('2');

    const before = api.callsTo('GET', RUNS).length;
    await retention.refreshButton.click();

    await expect.poll(() => api.callsTo('GET', RUNS).length).toBe(before + 1);
    expect(lastQuery(api).get('pageNumber')).toBe('2');
  });

  test('says so when no cleanup has run', async ({ page, api }) => {
    api.mock(`GET ${RUNS}`, pagedRetentionRuns([]));
    const retention = new RetentionCleanupPage(page);
    await retention.goto();

    await expect(retention.emptyState).toContainText('No retention cleanup has run yet.');
    await expect(retention.table).toHaveCount(0);
  });

  test('shows why the history could not be loaded, and tries again', async ({ page, api }) => {
    api.mock(`GET ${RUNS}`, { status: 500, json: { title: 'Server Error', detail: 'The database is down.' } });
    const retention = new RetentionCleanupPage(page);
    await retention.goto();

    await expect(page.getByRole('alert')).toContainText('The database is down.');
    await expect(retention.emptyState).toHaveCount(0);
    await expect(page.locator('.toast-error')).toHaveCount(0);

    api.mock(`GET ${RUNS}`, pagedRetentionRuns());
    await page.getByRole('button', { name: 'Try again' }).click();

    await expect(retention.rows).toHaveCount(retentionRuns.length);
  });

  test('sends a user without the permission to the unauthorized page', async ({ page, api }) => {
    api.mock(`GET ${RUNS}`, { status: 403 });

    await page.goto('/retention-cleanup');

    await page.waitForURL('**/unauthorized');
  });
});

test.describe('requesting a cleanup', () => {
  test.beforeEach(({ api }) => {
    api.mock(`GET ${RUNS}`, pagedRetentionRuns(retentionRuns, 25));
    api.mock(`GET ${SETTINGS}`, retentionSettings);
  });

  test('starts from the configured window, warns, and shows the new run', async ({ page, api }) => {
    api.mock(`POST ${RUNS}`, { status: 201, json: startedRun });
    const retention = new RetentionCleanupPage(page);
    await retention.goto();
    await page.getByRole('button', { name: 'Next page' }).click();
    await expect.poll(() => lastQuery(api).get('pageNumber')).toBe('2');
    await retention.requestButton.click();

    await expect(retention.windowCount).toHaveValue('3');
    await expect(retention.requestDialog).toContainText('Configured: 3 months');
    await expect(retention.requestWarning)
      .toContainText('This permanently deletes clinical data. It cannot be undone.');
    await expect(retention.requestWarning).toContainText('at every facility, that finished more than 3 months ago');
    await expect(retention.shorterWarning).toHaveCount(0);
    expect(api.callsTo('POST', RUNS)).toHaveLength(0);

    await retention.confirmButton.click();

    await expect(retention.requestDialog).toHaveCount(0);
    await expect(page.getByText('Cleanup requested. Reports: 4.')).toBeVisible();
    expect(api.callsTo('POST', RUNS).map(call => call.postData)).toEqual(['{"window":"P3M"}']);
    await expect.poll(() => lastQuery(api).get('pageNumber')).toBe('1');
  });

  test('warns again when the window is shorter than the configured one', async ({ page, api }) => {
    api.mock(`POST ${RUNS}`, { status: 201, json: startedRun });
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();

    await retention.chooseUnit('Days');

    await expect(retention.requestWarning).toContainText('finished more than 3 days ago');
    await expect(retention.shorterWarning).toContainText('shorter than the configured 3 months');

    await retention.confirmButton.click();
    await expect(retention.requestDialog).toHaveCount(0);
    expect(api.callsTo('POST', RUNS)[0].postData).toBe('{"window":"P3D"}');
  });

  test('requests nothing when Enter is pressed in the window field', async ({ page, api }) => {
    api.mock(`POST ${RUNS}`, { status: 201, json: startedRun });
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();

    await retention.windowCount.fill('1');
    await retention.windowCount.press('Enter');

    await expect(retention.confirmButton).toHaveText('Delete Clinical Data');
    await retention.confirmButton.click();
    await expect(retention.requestDialog).toHaveCount(0);
    expect(api.callsTo('POST', RUNS).map(call => call.postData)).toEqual(['{"window":"P1M"}']);
  });

  test('accepts only a window within the limits of its unit', async ({ page }) => {
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();

    for (const value of ['37', '0', '1.5', '']) {
      await retention.windowCount.fill(value);
      await retention.windowCount.blur();
      await expect(retention.requestDialog).toContainText('Enter a whole number from 1 to 36.');
      await expect(retention.confirmButton).toBeDisabled();
    }

    await retention.windowCount.fill('37');
    await retention.chooseUnit('Days');
    await expect(retention.confirmButton).toBeEnabled();
  });

  test('deletes nothing when it is canceled', async ({ page, api }) => {
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();

    await retention.requestDialog.getByRole('button', { name: 'Cancel' }).click();

    await expect(retention.requestDialog).toHaveCount(0);
    expect(api.callsTo('POST', RUNS)).toHaveLength(0);
  });

  test('says so when no report is eligible, until the window changes', async ({ page, api }) => {
    api.mock(`POST ${RUNS}`, nothingEligible);
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();
    await retention.confirmButton.click();

    const answer = retention.requestDialog.getByRole('status');
    await expect(answer).toContainText(/No report that finished before Sep 18, 2026, 3:00:00\sAM is eligible/);

    await retention.windowCount.fill('2');
    await expect(answer).toHaveCount(0);
  });

  test('explains a refusal and links to the run that is still going', async ({ page, api }) => {
    api.mock(`GET ${RUNS}/${severalCleanupsDetail.runId}`, severalCleanupsDetail);
    api.mock(`POST ${RUNS}`, {
      status: 409,
      json: {
        title: 'Conflict',
        activeRunId: severalCleanupsDetail.runId,
        activeRunStartedDateTime: '2026-12-18T07:00:00+00:00'
      }
    });
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();
    await retention.confirmButton.click();

    const refusal = retention.requestDialog.getByRole('alert');
    await expect(refusal).toContainText('Another cleanup is still running, so this one was not started.');
    await expect(refusal).toContainText(/It started Dec 18, 2026, 2:00:00\sAM/);

    await refusal.getByRole('link', { name: 'View the running cleanup' }).click();
    await expect(page).toHaveURL(new RegExp(`/retention-cleanup/${severalCleanupsDetail.runId}$`));
    await expect(retention.requestDialog).toHaveCount(0);
  });

  test('shows the reason of a refusal that names no run', async ({ page, api }) => {
    api.mock(`POST ${RUNS}`, {
      status: 409,
      json: { title: 'Conflict', detail: 'Another retention run is being started.' }
    });
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();
    await retention.confirmButton.click();

    const refusal = retention.requestDialog.getByRole('alert');
    await expect(refusal).toContainText('Another retention run is being started.');
    await expect(refusal).not.toContainText('may have started anyway');
  });

  test('says that a failed request may have started a run', async ({ page, api }) => {
    api.mock(`POST ${RUNS}`, { status: 500, json: { title: 'Server Error', detail: 'Kafka is down.' } });
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();
    await retention.confirmButton.click();

    const failure = retention.requestDialog.getByRole('alert');
    await expect(failure).toContainText('Kafka is down.');
    await expect(failure).toContainText('It may have started anyway.');
    await expect(retention.confirmButton).toBeEnabled();
  });

  test('sends one request, and cannot be closed while it waits', async ({ page, api }) => {
    let answer = (): void => undefined;
    const waiting = new Promise<void>(resolve => (answer = resolve));
    api.mock(`POST ${RUNS}`, async route => {
      await waiting;
      await route.fulfill({ status: 201, json: startedRun });
    });
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();
    await retention.confirmButton.click();

    await expect(retention.requestDialog.getByRole('button', { name: 'Requesting...' })).toBeDisabled();
    await page.keyboard.press('Escape');
    await expect(retention.requestDialog).toBeVisible();

    answer();
    await expect(retention.requestDialog).toHaveCount(0);
    expect(api.callsTo('POST', RUNS)).toHaveLength(1);
  });

  test('cannot start when the configured window is not valid', async ({ page, api }) => {
    api.mock(`GET ${SETTINGS}`, { ...retentionSettings, window: null });
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();

    await expect(retention.requestDialog.getByRole('alert'))
      .toContainText('The configured retention window is not valid');
    await expect(retention.confirmButton).toBeDisabled();
  });

  test('shows why the settings could not be loaded, and tries again', async ({ page, api }) => {
    api.mock(`GET ${SETTINGS}`, { status: 500, json: { title: 'Server Error', detail: 'Report is down.' } });
    const retention = new RetentionCleanupPage(page);
    await retention.openRequestDialog();

    await expect(retention.requestDialog.getByRole('alert')).toContainText('Report is down.');
    await expect(retention.confirmButton).toBeDisabled();

    api.mock(`GET ${SETTINGS}`, retentionSettings);
    await retention.requestDialog.getByRole('button', { name: 'Try again' }).click();

    await expect(retention.windowCount).toHaveValue('3');
  });
});

test.describe('one run', () => {
  test('opens from the history and shows each service, with the error of a failed one', async ({ page, api }) => {
    api.mock(`GET ${RUNS}`, pagedRetentionRuns());
    api.mock(`GET ${RUNS}/${partialRun.runId}`, partialRunDetail);
    const retention = new RetentionCleanupPage(page);
    await retention.goto();

    await retention.rows.nth(3).getByRole('link').click();

    await expect(page).toHaveURL(new RegExp(`/retention-cleanup/${partialRun.runId}$`));
    await expect(retention.summary).toContainText('Partly failed');
    await expect(retention.summary).toContainText('Not completed');
    await expect(retention.summary).toContainText('Requested by Test Admin');
    await expect(retention.services).toHaveCount(2);
    await expect(retention.services.nth(0).locator('td')).toHaveText(
      ['Report', 'Completed', '3', '0', '0', '1,200', /Dec 17, 2026, 10:01:00\sAM/]);
    await expect(retention.services.nth(1)).toContainText('Partly failed');

    await expect(retention.failures).toHaveCount(1);
    await expect(retention.failures).toContainText('The validation results could not be deleted.');
    await expect(retention.failures.getByRole('link', { name: FAILED_REPORT }))
      .toHaveAttribute('href', `/tenant/facility/${FAILED_FACILITY}/report/${FAILED_REPORT}`);

    await page.getByRole('link', { name: 'Cleanup History' }).click();
    await expect(retention.rows).toHaveCount(retentionRuns.length);
  });

  test('groups the services by cleanup when the run has several', async ({ page, api }) => {
    api.mock(`GET ${RUNS}/${severalCleanupsDetail.runId}`, severalCleanupsDetail);
    const retention = new RetentionCleanupPage(page);
    await retention.gotoRun(severalCleanupsDetail.runId);

    await expect(retention.summary).toContainText('still running');
    await expect(retention.cleanups).toHaveCount(2);
    const [first, second] = [retention.cleanups.nth(0), retention.cleanups.nth(1)];

    await expect(first.locator('.cleanup-heading')).toHaveText(/Cleanup 1 of 2\s*Failed\s*Reports: 1/);
    await expect(first).not.toContainText('still running');
    await expect(first).toContainText('Whole cleanup: No error message was recorded.');

    await expect(second.locator('.cleanup-heading'))
      .toHaveText(/Cleanup 2 of 2\s*Partly failed\s*still running\s*Reports: 2/);
    const [report, measureEval] = [0, 1].map(index => second.getByTestId('retention-service').nth(index));
    await expect(report).not.toContainText('still running');
    await expect(measureEval.locator('td').nth(1)).toHaveText(/Failed\s*still running/);
    // It replied for one report, so the column is about finishing and not about the latest reply.
    await expect(second.getByRole('columnheader').last()).toHaveText('Finished');
    await expect(measureEval.locator('td').last()).toHaveText('Waiting');
  });

  test('does not show a run as working when its last service is no longer expected to reply', async ({ page, api }) => {
    api.mock(`GET ${RUNS}`, pagedRetentionRuns([abandonedRunDetail]));
    api.mock(`GET ${RUNS}/${abandonedRunDetail.runId}`, abandonedRunDetail);
    const retention = new RetentionCleanupPage(page);
    await retention.goto();
    await expect(retention.rows.first()).toContainText('Not finished');
    await expect(retention.rows.first()).not.toContainText('In progress');

    await retention.gotoRun(abandonedRunDetail.runId);

    await expect(retention.summary).toContainText('Not finished');
    await expect(retention.services.nth(0)).toContainText('no longer expected to reply');
    await expect(retention.services.nth(0).locator('td').nth(1)).toHaveText('Not finished');
    await expect(retention.services.nth(0).locator('td').last()).toHaveText('Not finished');
    await expect(retention.services.nth(1)).not.toContainText('no longer expected to reply');
    await expect(retention.cleanups).not.toContainText('Waiting');
  });

  test('marks a service that replies once for the whole cleanup', async ({ page, api }) => {
    api.mock(`GET ${RUNS}/${severalCleanupsDetail.runId}`, severalCleanupsDetail);
    const retention = new RetentionCleanupPage(page);
    await retention.gotoRun(severalCleanupsDetail.runId);

    await expect(retention.services.filter({ hasText: 'replies once per cleanup' })).toHaveCount(1);
    await expect(retention.services.filter({ hasText: 'Audit' })).toContainText('replies once per cleanup');
  });

  test('shows the reason when no service was asked', async ({ page, api }) => {
    api.mock(`GET ${RUNS}/${failedRun.runId}`, failedRunDetail);
    const retention = new RetentionCleanupPage(page);
    await retention.gotoRun(failedRun.runId);

    await expect(retention.cleanups).toContainText('No service was asked to delete anything.');
    await expect(retention.cleanups).toContainText('Retention:Participants:0 has no Scope.');
    await expect(retention.services).toHaveCount(0);
  });

  for (const status of [400, 404]) {
    test(`says the run does not exist when the API answers ${status}`, async ({ page, api }) => {
      api.mock(`GET ${RUNS}/unknown`, { status, json: { title: 'No run', detail: 'No such run.' } });
      await new RetentionCleanupPage(page).gotoRun('unknown');

      await expect(page.getByRole('alert')).toContainText('This retention cleanup run does not exist.');
    });
  }

  test('shows why the run could not be loaded, and tries again', async ({ page, api }) => {
    const path = `GET ${RUNS}/${partialRun.runId}`;
    api.mock(path, { status: 500, json: { title: 'Server Error', detail: 'The database is down.' } });
    const retention = new RetentionCleanupPage(page);
    await retention.gotoRun(partialRun.runId);

    await expect(page.getByRole('alert')).toContainText('The database is down.');

    api.mock(path, partialRunDetail);
    await page.getByRole('button', { name: 'Try again' }).click();

    await expect(retention.services).toHaveCount(2);
  });
});
