import { Locator, Page } from '@playwright/test';

/** /retention-cleanup and /retention-cleanup/:runId: the retention history and one run. */
export class RetentionCleanupPage {
  readonly header: Locator;
  readonly table: Locator;
  readonly rows: Locator;
  readonly emptyState: Locator;
  readonly refreshButton: Locator;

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

  async gotoRun(runId: string): Promise<void> {
    await this.page.goto(`/retention-cleanup/${runId}`);
    await this.runHeader.waitFor();
  }
}
