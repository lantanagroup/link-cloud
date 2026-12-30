import { Page } from '@playwright/test';
import { test, expect } from '../support/test';
import { ApiMock } from '../support/api-mock';
import { reportSchedules } from '../fixtures/report-summaries';
import { IReportEntry, IReportEntrySummary, SubmissionStatus } from '../../src/app/interfaces/report/report-entry.interface';
import { IReportSchedule } from '../../src/app/interfaces/report/report-schedule.interface';
import { ReportStatus } from '../../src/app/interfaces/report/report-status';
import { PatientReportingStatus } from '../../src/app/interfaces/report/patient-reporting-status';
import { failedReportEntry, reportEntry } from '../fixtures/report-entries';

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
  // The bundle download follows this one, not the older submission status above.
  patientReportingStatus: PatientReportingStatus.Submitted,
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
function mockReportView(api: ApiMock, retentionStatus?: string, entries: IReportEntry[] = [],
                        reportStatus: ReportStatus | null = ReportStatus.Completed,
                        changes: Partial<IReportSchedule> = {}): void {
  // A report gets its completed date when its files are whole, which is what the download waits for.
  const finished = reportStatus === ReportStatus.Completed || reportStatus === ReportStatus.CompletedNotSubmitted;
  api.mock(`GET /api/aggregate/reports/summaries/${report.id}`, {
    ...report, retentionStatus, reportStatus,
    completedDate: finished ? '2026-06-01T01:00:00Z' : null,
    submitReportDateTime: reportStatus === ReportStatus.Completed ? new Date('2026-06-01T01:00:00Z') : undefined,
    ...changes,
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
    await expect(page.getByTestId('report-status')).toHaveText('Completed');
  });
}

test('a report that has never been in a cleanup shows no retention notice or badge', async ({ page, api }) => {
  mockReportView(api, 'None');
  await page.goto(path);

  await expect(page.getByTestId('report-status')).toHaveText('Completed');
  await expect(page.getByRole('link', { name: 'Download Report' })).toHaveAttribute('href', `/api/Submission/${report.facilityId}/${report.id}`);
  await expect(page.getByTestId('retention-notice')).toHaveCount(0);
  await expect(page.getByTestId('retention-status')).toHaveCount(0);
});

test('an incomplete report shows a disabled download with a reason', async ({ page, api }) => {
  mockReportView(api, 'None', [], ReportStatus.Pending);
  await page.goto(path);

  await expect(page.getByTestId('report-status')).toHaveText('Pending');
  // This report's end-of-period job has run, so it is in progress, not waiting for its period.
  await expect(page.getByTestId('reporting-period-open')).toHaveCount(0);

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

// LEGLINK-1236: the download follows the report's lifecycle status, and nothing reads the older status.
for (const [name, reportStatus, changes, label] of [
  ['a Failure report, which never gets a manifest', ReportStatus.Failure, {}, 'Failure'],
  // The status turns Completed when the last patient is final, before the manifest is written.
  ['a Completed report whose files are not whole yet', ReportStatus.Completed, { completedDate: null }, 'Completed'],
  ['a report with no status', null, {}, 'Not recorded'],
] as [string, ReportStatus | null, Partial<IReportSchedule>, string][]) {
  test(`the download is unavailable for ${name}`, async ({ page, api }) => {
    mockReportView(api, 'None', [], reportStatus, changes);
    await page.goto(path);

    await expect(page.getByTestId('report-status')).toHaveText(label);
    const link = page.getByTestId('download-report-control').getByRole('link', { name: 'Download Report' });
    await expect(link).toBeDisabled();
    await expect(link).not.toHaveAttribute('href');
  });
}

test('a Pending report still inside its reporting period says so', async ({ page, api }) => {
  mockReportView(api, 'None', [], ReportStatus.Pending, { endOfReportPeriodJobHasRun: false });
  await page.goto(path);

  await expect(page.getByTestId('report-status')).toHaveText('Pending');
  await expect(page.getByTestId('reporting-period-open')).toHaveText('Reporting period open');
});

test('a completed report that skipped submission can be downloaded', async ({ page, api }) => {
  mockReportView(api, 'None', [], ReportStatus.CompletedNotSubmitted);
  await page.goto(path);

  await expect(page.getByTestId('report-status')).toHaveText('Completed (Submission Skipped)');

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

// A patient from before the Reporting Status existed has none until it is backfilled; nothing is assumed about it.
test('the patient dialog disables the bundle for a patient with no Reporting Status', async ({ page, api }) => {
  mockReportView(api, 'None', [{ ...patientEntry, patientReportingStatus: null }]);
  await page.goto(path);
  await page.getByRole('button', { name: 'View Details' }).click();

  const control = page.getByTestId('download-report-entry-files-control');
  await expect(control.getByRole('link', { name: 'Download Patient Bundle' })).toBeDisabled();
  await expect(control).toHaveAttribute('aria-label', 'Unavailable: this report entry has not completed.');
});

test('the patient dialog disables the bundle while the patient is still in progress', async ({ page, api }) => {
  // The older submission status says Submitted here, to show that it is no longer what decides.
  mockReportView(api, 'None', [{ ...patientEntry, patientReportingStatus: PatientReportingStatus.Submission }]);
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
  mockReportView(api, 'None', [{ ...patientEntry, patientReportingStatus: PatientReportingStatus.NotSubmitted }]);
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
  ['Reporting Status', 'PatientReportingStatus'],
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

// LEGLINK-1236: one Reporting Status per patient, in place of the reporting and submission statuses.
test.describe('patient reporting status', () => {
  const ENTRIES = '/api/entries/search';
  const patientRow = (page: Page, patientId: string) => page.getByRole('row').filter({ hasText: patientId });
  const statusOf = (page: Page, patientId: string) =>
    patientRow(page, patientId).getByTestId('patient-reporting-status').locator('.patient-reporting-status');
  const lastEntriesQuery = (api: ApiMock): URLSearchParams => {
    const calls = api.callsTo('GET', ENTRIES);
    expect(calls.length, 'expected at least one patient search').toBeGreaterThan(0);
    return new URL(calls[calls.length - 1].url).searchParams;
  };
  const mockSummary = (api: ApiMock, patientReportingStatusCounts: Record<string, number>): void => {
    api.mock(`GET /api/entries/schedules/${report.id}/summary`, { ...emptyEntrySummary, patientReportingStatusCounts });
  };

  test('each patient shows its Reporting Status, colour-coded, and the old statuses are gone', async ({ page, api }) => {
    mockReportView(api, 'None', [
      reportEntry('patient-submitted', PatientReportingStatus.Submitted),
      reportEntry('patient-evaluating', PatientReportingStatus.InitialEvaluation),
      reportEntry('patient-validating', PatientReportingStatus.Validation),
      failedReportEntry('patient-failed', 'Query timed out'),
      reportEntry('patient-excluded', PatientReportingStatus.NotReportable),
      reportEntry('patient-old'),
    ]);
    await page.goto(path);

    // Green for success, yellow while in progress, red for a failure. The colours come from the global
    // stylesheet, so asserting them also proves it reached the grid.
    await expect(statusOf(page, 'patient-submitted')).toHaveText('Submitted');
    await expect(statusOf(page, 'patient-submitted')).toHaveCSS('background-color', 'rgb(236, 253, 245)');
    await expect(statusOf(page, 'patient-evaluating')).toHaveText('Initial Evaluation');
    await expect(statusOf(page, 'patient-evaluating')).toHaveCSS('background-color', 'rgb(254, 249, 195)');
    await expect(statusOf(page, 'patient-validating')).toHaveText('Validation');
    await expect(statusOf(page, 'patient-validating')).toHaveCSS('background-color', 'rgb(254, 249, 195)');
    await expect(statusOf(page, 'patient-failed')).toHaveText('Failed');
    await expect(statusOf(page, 'patient-failed')).toHaveCSS('background-color', 'rgb(254, 226, 226)');
    await expect(statusOf(page, 'patient-excluded')).toHaveText('Not Reportable');
    // A patient from before the status existed has none, and says so rather than showing an empty cell.
    await expect(statusOf(page, 'patient-old')).toHaveText('Not recorded');

    await expect(page.getByRole('columnheader', { name: 'Reporting Status' })).toBeVisible();
    await expect(page.getByRole('columnheader', { name: 'Submission Status' })).toHaveCount(0);
    await expect(page.getByRole('combobox', { name: 'Reporting Status' })).toBeVisible();
    await expect(page.getByRole('combobox', { name: 'Submission Status' })).toHaveCount(0);
    await expect(page.getByRole('combobox', { name: 'Report Status' })).toHaveCount(0);
    await expect(page.getByText('Submission Status')).toHaveCount(0);
    await expect(page.getByText('Pending Validation')).toHaveCount(0);
  });

  test('each patient shows whether it passed validation and how many messages it produced', async ({ page, api }) => {
    const validationOf = (patientId: string) => patientRow(page, patientId).getByTestId('patient-validation');
    mockReportView(api, 'None', [
      reportEntry('patient-clean', PatientReportingStatus.Submitted, { validationPassed: true, validationMessageCount: 0 }),
      reportEntry('patient-warned', PatientReportingStatus.Submitted, { validationPassed: true, validationMessageCount: 1 }),
      // Did not pass, and was submitted all the same: the result is not a Reporting Status.
      reportEntry('patient-flagged', PatientReportingStatus.Submitted, { validationPassed: false, validationMessageCount: 12 }),
      reportEntry('patient-early', PatientReportingStatus.InitialEvaluation),
    ]);
    await page.goto(path);

    await expect(page.getByRole('columnheader', { name: 'Validation', exact: true })).toBeVisible();
    await expect(validationOf('patient-clean')).toHaveText('Passed No messages');
    await expect(validationOf('patient-clean').locator('.validation-outcome')).toHaveCSS('color', 'rgb(4, 120, 87)');
    await expect(validationOf('patient-warned')).toHaveText('Passed 1 message');
    await expect(validationOf('patient-flagged')).toHaveText('Not passed 12 messages');
    // Amber, not the red of a failed patient.
    await expect(validationOf('patient-flagged').locator('.validation-outcome')).toHaveCSS('color', 'rgb(180, 83, 9)');
    await expect(statusOf(page, 'patient-flagged')).toHaveText('Submitted');
    // Not validated yet.
    await expect(validationOf('patient-early')).toHaveText('-');

    await page.getByRole('row').filter({ hasText: 'patient-flagged' }).getByRole('button', { name: 'View Details' }).click();
    await expect(page.getByRole('dialog').getByTestId('patient-validation')).toHaveText('Not passed 12 messages');
  });

  test('a failed status opens the error that was reported, and no other status opens anything', async ({ page, api }) => {
    const error = 'InitialAcquisition failed: the EHR returned 503 for Encounter.\nLog ids: 41, 42';
    mockReportView(api, 'None', [
      failedReportEntry('patient-failed', error),
      reportEntry('patient-submitted', PatientReportingStatus.Submitted),
    ]);
    await page.goto(path);
    await expect(statusOf(page, 'patient-submitted')).toBeVisible();
    await expect(patientRow(page, 'patient-submitted').getByTestId('patient-reporting-status').getByRole('button')).toHaveCount(0);
    const searches = api.callsTo('GET', ENTRIES).length;

    await page.getByRole('button', { name: 'Failed: view the error details for patient patient-failed' }).click();

    // Found by its accessible name: the dialog is named by its title, which a screen reader announces.
    const dialog = page.getByRole('dialog', { name: 'Patient Reporting Failure' });
    await expect(dialog).toBeVisible();
    await expect(dialog.getByTestId('failed-patient')).toHaveCount(1);
    await expect(dialog.getByTestId('failed-patient')).toContainText('patient-failed');
    await expect(dialog.getByTestId('failed-patient-error')).toHaveText(error);
    // The list already carried the error, so opening it asks the server for nothing.
    expect(api.callsTo('GET', ENTRIES).length).toBe(searches);

    await dialog.getByRole('button', { name: 'Close' }).click();
    await expect(dialog).toHaveCount(0);
  });

  test('a failure with no message says none was recorded', async ({ page, api }) => {
    mockReportView(api, 'None', [failedReportEntry('patient-failed', null)]);
    await page.goto(path);

    await statusOf(page, 'patient-failed').click();

    await expect(page.getByRole('dialog').getByTestId('failed-patient-error'))
      .toHaveText('No error message was recorded for this failure.');
  });

  test('filtering by Reporting Status sends one status name per selection', async ({ page, api }) => {
    mockReportView(api, 'None', [reportEntry('patient-a', PatientReportingStatus.Submitted)]);
    await page.goto(path);
    await expect(statusOf(page, 'patient-a')).toBeVisible();

    // While nothing is chosen the label sits inside the field, over the select, so the field takes the click.
    await page.locator('mat-form-field').filter({ hasText: 'Reporting Status' }).click();
    await expect(page.getByRole('option')).toHaveCount(13);
    await page.getByRole('option', { name: 'Failed', exact: true }).click();
    await page.getByRole('option', { name: 'Initial Evaluation', exact: true }).click();
    await page.keyboard.press('Escape');

    await expect.poll(() => lastEntriesQuery(api).getAll('patientReportingStatuses'))
      .toEqual(['InitialEvaluation', 'Failed']);
    expect(lastEntriesQuery(api).has('reportingStatuses')).toBe(false);
    expect(lastEntriesQuery(api).has('submissionStatuses')).toBe(false);

    await page.getByRole('button', { name: 'Clear Filters' }).click();
    await expect.poll(() => lastEntriesQuery(api).has('patientReportingStatuses')).toBe(false);
  });

  test('a report with failed patients says so, and shows them when asked', async ({ page, api }) => {
    mockReportView(api, 'None', [failedReportEntry('patient-failed', 'Query timed out')]);
    mockSummary(api, { Failed: 2, Submitted: 40 });
    await page.goto(path);

    const indicator = page.getByTestId('critical-reporting-issues');
    await expect(indicator).toHaveText('2 failed patients');
    await expect(indicator).toHaveAccessibleName(
      'Critical reporting issues: 2 failed patients. Show them in the patient list.');
    // The report keeps its own status beside the indicator.
    await expect(page.getByTestId('report-status')).toHaveText('Completed');

    await indicator.click();

    await expect.poll(() => lastEntriesQuery(api).getAll('patientReportingStatuses')).toEqual(['Failed']);
    expect(lastEntriesQuery(api).get('pageNumber')).toBe('1');
  });

  test('a report with no failed patients shows no critical reporting issues', async ({ page, api }) => {
    mockReportView(api, 'None', [reportEntry('patient-a', PatientReportingStatus.Submitted)]);
    mockSummary(api, { Submitted: 40, NotReportable: 3 });
    await page.goto(path);

    await expect(statusOf(page, 'patient-a')).toBeVisible();
    await expect(page.getByTestId('critical-reporting-issues')).toHaveCount(0);
  });

  test('a report opened on its failed patients loads them, already filtered', async ({ page, api }) => {
    mockReportView(api, 'None', [failedReportEntry('patient-failed', 'Query timed out')]);
    await page.goto(`${path}?reportingStatus=Failed`);

    await expect(statusOf(page, 'patient-failed')).toBeVisible();
    const searches = api.callsTo('GET', ENTRIES);
    expect(searches.length).toBe(1);
    expect(new URL(searches[0].url).searchParams.getAll('patientReportingStatuses')).toEqual(['Failed']);
    await expect(page.getByRole('combobox', { name: 'Reporting Status' })).toContainText('Failed');
  });

  test('the patient details show the Reporting Status and, for a failure, its error', async ({ page, api }) => {
    mockReportView(api, 'None', [failedReportEntry('patient-failed', 'Evaluation failed')]);
    await page.goto(path);

    await page.getByRole('button', { name: 'View Details' }).click();

    const dialog = page.getByRole('dialog');
    await expect(dialog.getByTestId('patient-reporting-status')).toHaveText('Failed');
    await expect(dialog.getByTestId('failed-patient-error')).toHaveText('Evaluation failed');
    await expect(dialog.getByText('Submission Status')).toHaveCount(0);
    await expect(dialog.getByText('Validation Status')).toHaveCount(0);
  });
});
