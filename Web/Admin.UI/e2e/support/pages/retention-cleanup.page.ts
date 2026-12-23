import { Locator, Page } from '@playwright/test';

/** /retention-cleanup and /retention-cleanup/:runId: the retention history and one run. */
export class RetentionCleanupPage {
  readonly header: Locator;
  readonly table: Locator;
  readonly rows: Locator;
  readonly emptyState: Locator;
  readonly refreshButton: Locator;

  readonly requestButton: Locator;
  readonly requestDialog: Locator;
  readonly windowCount: Locator;
  readonly requestWarning: Locator;
  readonly shorterWarning: Locator;
  readonly confirmButton: Locator;

  readonly runHeader: Locator;
  readonly summary: Locator;
  readonly cleanups: Locator;
  readonly services: Locator;
  readonly failures: Locator;

  constructor(readonly page: Page) {
    this.header = page.getByTestId('retention-runs-header');
    this.table = page.getByTestId('retention-runs-table');
    this.rows = this.table.locator('tr[mat-row]');
    this.emptyState = page.getByTestId('retention-runs-empty-state');
    this.refreshButton = page.getByRole('button', { name: 'Refresh' });

    this.requestButton = page.getByRole('button', { name: 'Request Retention Cleanup' });
    this.requestDialog = page.getByRole('dialog');
    this.windowCount = this.requestDialog.getByLabel('Retention window');
    this.requestWarning = page.getByTestId('retention-request-warning');
    this.shorterWarning = page.getByTestId('retention-request-shorter');
    this.confirmButton = this.requestDialog.getByRole('button', { name: 'Delete Clinical Data' });

    this.runHeader = page.getByTestId('retention-run-header');
    this.summary = page.getByTestId('retention-run-summary');
    this.cleanups = page.getByTestId('retention-cleanup');
    this.services = page.getByTestId('retention-service');
    this.failures = page.getByTestId('retention-failures');
  }

  async goto(): Promise<void> {
    await this.page.goto('/retention-cleanup');
    await this.header.waitFor();
  }

  async openRequestDialog(): Promise<void> {
    await this.goto();
    await this.requestButton.click();
    await this.requestDialog.waitFor();
  }

  async chooseUnit(unit: 'Months' | 'Days'): Promise<void> {
    await this.requestDialog.getByRole('combobox', { name: 'Unit' }).click();
    await this.page.getByRole('option', { name: unit }).click();
  }

  async gotoRun(runId: string): Promise<void> {
    await this.page.goto(`/retention-cleanup/${runId}`);
    await this.runHeader.waitFor();
  }
}
