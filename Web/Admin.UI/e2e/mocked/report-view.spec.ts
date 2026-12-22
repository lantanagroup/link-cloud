import { test, expect } from '../support/test';
import { ApiMock } from '../support/api-mock';
import { reportSchedules } from '../fixtures/report-summaries';
import { IReportEntry, IReportEntrySummary, SubmissionStatus } from '../../src/app/interfaces/report/report-entry.interface';
import { ScheduleStatus } from '../../src/app/interfaces/report/schedule-status';

const report = reportSchedules[0];
const path = `/tenant/facility/${report.facilityId}/report/${report.id}`;

const emptyEntrySummary: IReportEntrySummary = {
  reportTypeCounts: {},
  reportingStatusCounts: {},
  submissionStatusCounts: {},
};

/** One evaluated patient, enough for the patient dialog to open. */
const patientEntry: IReportEntry = {
  id: 'cccccccc-0000-0000-0000-000000000001',
  createDate: new Date('2026-06-01T00:00:00Z'),
  facilityId: report.facilityId,
  reportScheduleId: report.id,
  patientId: 'test-patient-1',
  reportingStatus: 3,
  submissionStatus: SubmissionStatus.Submitted,
  aggregateReportUri: '',
  aggregateReportBlobName: '',
  measureReports: [{
    measureReportId: 'dddddddd-0000-0000-0000-000000000001',
    status: 2,
    reportType: report.reportTypes[0],
    measureReportUri: '',
    measureReportFileName: '',
    resourceCount: { Patient: 1 },
  }],
};

/** Everything the report view requests on load — nothing else, so the tripwire stays meaningful. */
function mockReportView(api: ApiMock, retentionStatus?: string, entries: IReportEntry[] = [], status = ScheduleStatus.Submitted): void {
  api.mock(`GET /api/aggregate/reports/summaries/${report.id}`, {
    ...report, retentionStatus, status,
    submitReportDateTime: status === ScheduleStatus.Submitted ? new Date('2026-06-01T01:00:00Z') : undefined,
  });
  api.mock('GET /api/entries/search', {
    records: entries,
    metadata: { pageSize: 10, pageNumber: 1, totalCount: entries.length, totalPages: 1 },
  });
  api.mock(`GET /api/entries/schedules/${report.id}/summary`, emptyEntrySummary);
}

// LEGLINK-1216: the report is still there, with its status and history; only its clinical data is going or gone.
for (const [retentionStatus, notice, badge] of [
  ['Scrubbed', "This report's clinical data has been removed under the data retention policy. The report and its history are kept.", 'Clinical data removed'],
  ['PendingDeletion', "This report's clinical data is pending deletion and can no longer be downloaded. The report and its history are kept.", 'Clinical data pending deletion'],
]) {
  test(`${retentionStatus}: the report says what happened to its clinical data and keeps its status`, async ({ page, api }) => {
    mockReportView(api, retentionStatus);
    await page.goto(path);

    await expect(page.getByTestId('download-report-control').getByRole('link')).toBeDisabled();
    await expect(page.getByTestId('retention-notice')).toHaveText(notice);
    await expect(page.getByTestId('retention-notice')).toHaveAttribute('role', 'status');
    await expect(page.getByTestId('retention-status')).toHaveText(badge);
    await expect(page.getByText('Submitted', { exact: true }).first()).toBeVisible();
  });
}

test('a report that has never been in a cleanup shows no retention notice or badge', async ({ page, api }) => {
  mockReportView(api, 'None');
  await page.goto(path);

  await expect(page.getByText('Submitted', { exact: true }).first()).toBeVisible();
  await expect(page.getByRole('link', { name: 'Download Report' })).toHaveAttribute('href', `/api/Submission/${report.facilityId}/${report.id}`);
  await expect(page.getByTestId('retention-notice')).toHaveCount(0);
  await expect(page.getByTestId('retention-status')).toHaveCount(0);
});

test('an incomplete report shows a disabled download with a reason', async ({ page, api }) => {
  mockReportView(api, 'None', [], ScheduleStatus.EndOfPeriod);
  await page.goto(path);

  const control = page.getByTestId('download-report-control');
  const link = control.getByRole('link', { name: 'Download Report' });
  await expect(link).toBeVisible();
  await expect(link).toBeDisabled();
  await expect(link).toHaveCSS('filter', 'grayscale(1)');
  await expect(link).toHaveCSS('cursor', 'not-allowed');
  await expect(link).not.toHaveAttribute('href');
  await expect(control).toHaveAttribute('tabindex', '0');
  await control.hover();
  await expect(page.locator('.mat-mdc-tooltip-surface')).toHaveText('Unavailable: this report has not completed.');
});

test('a completed report that skipped submission can be downloaded', async ({ page, api }) => {
  mockReportView(api, 'None', [], ScheduleStatus.CompletedNotSubmitted);
  await page.goto(path);

  await expect(page.getByRole('link', { name: 'Download Report' })).toHaveAttribute('href', `/api/Submission/${report.facilityId}/${report.id}`);
});

// The patient dialog has no schedule of its own: it knows the status only because the report view passes it.
test('the patient dialog disables the evaluation input download once the clinical data has been removed', async ({ page, api }) => {
  const reason = "Unavailable: this report's clinical data has been removed.";
  mockReportView(api, 'Scrubbed', [patientEntry]);
  await page.goto(path);

  await page.getByRole('button', { name: 'View Details' }).click();

  const control = page.getByTestId('download-measure-eval-input-control');
  await expect(control.getByRole('button')).toBeDisabled();
  await expect(control.getByRole('button')).toHaveAccessibleName(reason);
  await expect(control).toHaveAttribute('tabindex', '0');
  await expect(control).toHaveAttribute('aria-label', reason);
  await control.hover();
  await expect(page.locator('.mat-mdc-tooltip-surface')).toHaveText(reason);

  const entryFilesControl = page.getByTestId('download-report-entry-files-control');
  await expect(entryFilesControl.getByRole('link')).toBeDisabled();
  await expect(entryFilesControl).toHaveAttribute('aria-label', reason);
});

test('the patient dialog offers the evaluation input download for a report that has never been in a cleanup', async ({ page, api }) => {
  mockReportView(api, 'None', [patientEntry]);
  await page.goto(path);

  await page.getByRole('button', { name: 'View Details' }).click();

  const control = page.getByTestId('download-measure-eval-input-control');
  await expect(control.getByRole('button', { name: 'Download Measure Eval Input' })).toBeEnabled();
  await expect(control).not.toHaveAttribute('tabindex');

  const entryFilesControl = page.getByTestId('download-report-entry-files-control');
  await expect(entryFilesControl.getByRole('link', { name: 'Download Patient Bundle' })).toBeEnabled();
  await expect(entryFilesControl).not.toHaveAttribute('tabindex');
});

test('the patient dialog disables the bundle while submission is in progress', async ({ page, api }) => {
  mockReportView(api, 'None', [{ ...patientEntry, submissionStatus: SubmissionStatus.Submitting }]);
  await page.goto(path);
  await page.getByRole('button', { name: 'View Details' }).click();
  const control = page.getByTestId('download-report-entry-files-control');
  const link = control.getByRole('link', { name: 'Download Patient Bundle' });
  await expect(link).toBeVisible();
  await expect(link).toBeDisabled();
  await expect(link).toHaveCSS('filter', 'grayscale(1)');
  await expect(link).toHaveCSS('cursor', 'not-allowed');
  await expect(link).not.toHaveAttribute('href');
  await expect(control).toHaveAttribute('tabindex', '0');
  await control.hover();
  await expect(page.locator('.mat-mdc-tooltip-surface')).toHaveText('Unavailable: this report entry has not completed.');
});

test('the patient dialog downloads the report entry files as a ZIP', async ({ page, api }) => {
  mockReportView(api, 'None', [patientEntry]);
  api.mock(`GET /api/submission/entries/${patientEntry.id}/files`, route => route.fulfill({
    status: 200,
    body: 'zip contents',
    contentType: 'application/zip',
    headers: { 'Content-Disposition': `attachment; filename="${patientEntry.patientId}.zip"` },
  }));
  await page.goto(path);
  await page.getByRole('button', { name: 'View Details' }).click();

  const downloading = page.waitForEvent('download');
  await page.getByRole('link', { name: 'Download Patient Bundle' }).click();
  const download = await downloading;

  expect(download.suggestedFilename()).toBe(`${patientEntry.patientId}.zip`);
  expect(api.unmatched).toEqual([]);
});

test('a patient bundle conflict displays the error in the main page', async ({ page, api }) => {
  mockReportView(api, 'None', [{ ...patientEntry, submissionStatus: SubmissionStatus.NotSubmitted }]);
  api.mock(`GET /api/submission/entries/${patientEntry.id}/files`, route => route.fulfill({
    status: 409,
    contentType: 'application/problem+json',
    body: JSON.stringify({ detail: 'Clinical data is pending deletion.' }),
  }));
  await page.goto(path);
  await page.getByRole('button', { name: 'View Details' }).click();

  const conflict = page.waitForResponse(response =>
    response.url().endsWith(`/submission/entries/${patientEntry.id}/files`) && response.status() === 409
  );
  await page.getByRole('link', { name: 'Download Patient Bundle' }).click();

  const response = await conflict;
  expect(response.frame()).toBe(page.mainFrame());
  await expect(page).toHaveURL(response.url());
  await expect(page.getByText('Clinical data is pending deletion.')).toBeVisible();
  expect(api.unmatched).toEqual([]);
});

for (const [header, field] of [
  ['Patient ID', 'PatientId'],
  ['Reporting Status', 'ReportingStatus'],
  ['Submission Status', 'SubmissionStatus'],
  ['Submitted', 'SubmitReportDateTime'],
]) {
  test(`sorting by ${header} asks the API for ${field} and returns to the first page`, async ({ page, api }) => {
    mockReportView(api, 'None', [patientEntry]);
    // Answers with the page that was asked for, as the API does, so the paginator shows the page it was sent to.
    api.mock('GET /api/entries/search', route => route.fulfill({
      json: {
        records: [patientEntry],
        metadata: {
          pageSize: 10,
          pageNumber: Number(new URL(route.request().url()).searchParams.get('pageNumber')),
          totalCount: 15,
          totalPages: 2,
        },
      },
    }));
    const lastQuery = (): URLSearchParams => {
      const calls = api.callsTo('GET', '/api/entries/search');
      expect(calls.length, 'expected at least one search request').toBeGreaterThan(0);
      return new URL(calls[calls.length - 1].url).searchParams;
    };
    const rangeLabel = page.locator('.mat-mdc-paginator-range-label');
    await page.goto(path);
    await page.getByRole('button', { name: 'Next page' }).click();
    await expect(rangeLabel).toHaveText('11 – 15 of 15');
    const sortButton = page.getByRole('columnheader').getByRole('button', { name: header, exact: true });

    await sortButton.click();
    await expect.poll(() => lastQuery().get('sortOrder')).toBe('0');
    expect(lastQuery().get('sortBy')).toBe(field);
    expect(lastQuery().get('pageNumber'), 'sorting resets paging').toBe('1');
    await expect(rangeLabel, 'the paginator is back on the first page').toHaveText('1 – 10 of 15');

    await sortButton.click();
    await expect.poll(() => lastQuery().get('sortOrder')).toBe('1');
    expect(lastQuery().get('sortBy')).toBe(field);
    expect(api.unmatched).toEqual([]);
  });
}
