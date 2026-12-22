import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, OnDestroy, OnInit } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { MatToolbarModule } from '@angular/material/toolbar';
import { RouterLink } from '@angular/router';
import { FontAwesomeModule } from '@fortawesome/angular-fontawesome';
import { faRotate } from '@fortawesome/free-solid-svg-icons';
import { Subscription } from 'rxjs';

import { IRetentionRun } from '../../../interfaces/report/retention-run.interface';
import {
  missingCompletionLabel,
  retentionTriggerLabel,
  retentionWindowLabel
} from '../../../interfaces/report/retention-run-display';
import { RetentionRunService } from '../../../services/gateway/report/retention-run.service';
import {
  RetentionRunRequestDialogComponent
} from '../retention-run-request-dialog/retention-run-request-dialog.component';
import { RetentionRunStatusComponent } from '../retention-run-status/retention-run-status.component';

/** The history of retention runs, newest first. See dev-docs/retention-check.md. */
@Component({
  selector: 'app-retention-run-list',
  imports: [
    DatePipe,
    FontAwesomeModule,
    MatPaginatorModule,
    MatTableModule,
    MatToolbarModule,
    RetentionRunStatusComponent,
    RouterLink
  ],
  templateUrl: './retention-run-list.component.html',
  styleUrls: ['./retention-run-list.component.scss']
})
export class RetentionRunListComponent implements OnInit, OnDestroy {
  readonly columns = ['started', 'completed', 'window', 'trigger', 'reports', 'status'];
  readonly pageSizeOptions = [10, 25, 50];
  readonly faRotate = faRotate;
  readonly missingCompletionLabel = missingCompletionLabel;
  readonly triggerLabel = retentionTriggerLabel;
  readonly windowLabel = retentionWindowLabel;

  runs: IRetentionRun[] = [];
  totalCount = 0;
  pageIndex = 0;
  pageSize = 10;

  loading = false;
  /** Why the history could not be loaded, when it could not. */
  error: string | null = null;

  private request?: Subscription;

  constructor(private retentionRunService: RetentionRunService,
              private changeDetector: ChangeDetectorRef,
              private dialog: MatDialog,
              private snackBar: MatSnackBar) {
  }

  ngOnInit(): void {
    this.load();
  }

  ngOnDestroy(): void {
    this.request?.unsubscribe();
  }

  /** True once a load has answered with no runs at all. */
  get isEmpty(): boolean {
    return !this.loading && !this.error && this.totalCount === 0;
  }

  onPage(event: PageEvent): void {
    this.pageIndex = event.pageIndex;
    this.pageSize = event.pageSize;
    this.load();
  }

  requestCleanup(): void {
    this.dialog.open(RetentionRunRequestDialogComponent, { width: '520px' }).afterClosed().subscribe(started => {
      if (started) {
        // The new run is at the top of the first page.
        this.pageIndex = 0;
        this.snackBar.open(`Cleanup requested. Reports: ${started.reportCount}.`, 'Close', { duration: 5000 });
      }

      // A request that failed can still have recorded a run.
      this.load();
    });
  }

  load(): void {
    // A newer request replaces one still in flight, so an old answer cannot overwrite a new one.
    this.request?.unsubscribe();
    this.loading = true;
    this.error = null;

    // The paginator counts pages from 0 and the API from 1.
    this.request = this.retentionRunService.search(this.pageIndex + 1, this.pageSize).subscribe({
      next: page => {
        this.runs = page.records;
        this.totalCount = page.metadata.totalCount;
        this.loading = false;
        this.changeDetector.markForCheck();
      },
      error: (error: HttpErrorResponse) => {
        this.runs = [];
        this.totalCount = 0;
        this.error = error.message;
        this.loading = false;
        this.changeDetector.markForCheck();
      }
    });
  }
}
