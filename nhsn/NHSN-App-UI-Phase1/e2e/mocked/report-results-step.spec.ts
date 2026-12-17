import {expect, test} from '../support/test';
import {
  censusComplete,
  draftAt,
  encounterComplete,
  facilityInfoComplete,
  fhirComplete,
  hslocComplete,
  reportComplete,
  reportResultsAcknowledged
} from '../fixtures/drafts';

/**
 * Report Results — step 11, as a facility with no reports sees it. Every test here arrives on a
 * seeded draft, and a seeded draft has generated nothing: `MockApiClient` lists the reports it
 * was asked for through `requestReport`, kept beside the draft (LEGLINK-1771), and none was. So
 * the list is empty, and the acknowledgement checkbox (disabled until a report exists) cannot be
 * ticked.
 *
 * A real facility arrives here having just requested a report, so for them an empty list is a
 * lag with a Refresh button. What they see meanwhile is the table's headers over a "No reports
 * have been generated yet." row. That row used to be unreachable: it sits inside the table, and
 * the table was drawn only when it had rows, so an empty list showed nothing at all
 * (LEGLINK-1762).
 *
 * The other half of this step — a report in the list, its detail view, the acknowledgement and
 * Continue — is reachable in mock mode by generating a report on step 10 first. It has no spec
 * here yet.
 */

function resultsDraft(overrides: Parameters<typeof draftAt>[1] = {}) {
  return draftAt('report-results', {
    facilityInfo: facilityInfoComplete(),
    fhir: fhirComplete(),
    census: censusComplete(),
    hsloc: hslocComplete(),
    encounter: encounterComplete(),
    report: reportComplete(),
    ...overrides
  });
}

test.describe('report results step', () => {
  test.beforeEach(async ({harness}) => {
    await harness.open({draft: resultsDraft(), path: '/onboarding/report-results'});
  });

  test('shows the table it promises, saying there are no reports yet', async ({page, onboarding}) => {
    // The copy points at a table, and there is one: its headers, over one row saying it is empty.
    await expect(onboarding.stepPanel).toContainText('patient reporting statuses can be found in the table below');

    const table = page.locator('.nhsn-link__report-results-table');
    await expect(table).toHaveCount(1);
    await expect(table.getByRole('columnheader', {name: 'Report Id', exact: true})).toBeVisible();
    await expect(table.getByRole('cell', {name: 'No reports have been generated yet.', exact: true})).toBeVisible();
    // Nothing failed, so nothing is announced as an error.
    expect(await onboarding.alertTexts()).toEqual([]);
  });

  test('cannot acknowledge, so refuses to continue', async ({page, onboarding}) => {
    const acknowledgement = page.getByRole('checkbox', {
      name: 'I acknowledge that the generated reports are accurate.'
    });
    await expect(acknowledgement).toBeDisabled();

    await onboarding.continueButton.click();

    expect(await onboarding.alertTexts()).toContain(
      'Please acknowledge that the generated reports are accurate before continuing.'
    );
    await onboarding.expectOnStep('report-results');
  });

  test('refreshing reports success and still shows no reports', async ({page, onboarding}) => {
    // Worth pinning that the empty list is not a load-timing artefact: the list is re-fetched,
    // the facility is told it refreshed, and the result is the same empty table.
    await page.getByRole('button', {name: /Refresh/}).click();

    // Notifications are toasts in `.notification-stack`, not `role="status"` regions inside the
    // step — the stack carries one `aria-live` for all of them, so there is no per-toast role.
    await expect(page.locator('.notification-stack')).toContainText('Report list refreshed.');
    await expect(page.locator('.nhsn-link__report-results-table')).toHaveCount(1);
    await expect(onboarding.stepPanel).toContainText('No reports have been generated yet.');
  });

  test('offers a way back to generate another report', async ({page, onboarding}) => {
    await page.getByRole('button', {name: '+ Generate New Report'}).click();

    await onboarding.expectOnStep('report');
  });

  test('is not satisfied by the acknowledgement on the draft, only by the one on the server', async ({onboarding, harness}) => {
    // The step's gate and `flow.ts`'s gate read different things. `flow.ts` asks the draft for
    // `reportResults.accuracyAcknowledged`, but Continue checks the report-scoped attestation
    // fetched with `getReportAcknowledgement(latestReportId)` — and with no report in the list
    // there is no id to fetch for, so that query never even runs.
    //
    // So the draft saying acknowledged changes nothing here: the obstacle is not "tick the box",
    // but "there is no report to acknowledge". The specs for steps 12 and 13 seed their drafts
    // rather than walk through this one, which would take generating a report on step 10 first.
    await harness.open({
      draft: resultsDraft({reportResults: reportResultsAcknowledged()}),
      path: '/onboarding/report-results'
    });

    await onboarding.continueButton.click();

    expect(await onboarding.alertTexts()).toContain(
      'Please acknowledge that the generated reports are accurate before continuing.'
    );
    await onboarding.expectOnStep('report-results');
  });
});
