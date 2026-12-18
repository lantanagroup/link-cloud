import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, OnDestroy, OnInit } from '@angular/core';
import { MatToolbarModule } from '@angular/material/toolbar';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { FontAwesomeModule } from '@fortawesome/angular-fontawesome';
import { faArrowLeft, faRotate } from '@fortawesome/free-solid-svg-icons';
import { Subscription } from 'rxjs';

import { IRetentionRunCleanup, IRetentionRunDetail } from '../../../interfaces/report/retention-run.interface';
import {
  missingCompletionLabel,
  retentionTriggerLabel,
  retentionWindowLabel
} from '../../../interfaces/report/retention-run-display';
import { RetentionRunService } from '../../../services/gateway/report/retention-run.service';
import { RetentionRunStatusComponent } from '../retention-run-status/retention-run-status.component';

/** One retention run: what each service answered, and why a service failed. */
@Component({
  selector: 'app-retention-run-detail',
  imports: [
    DatePipe,
    DecimalPipe,
    FontAwesomeModule,
    MatToolbarModule,
    RetentionRunStatusComponent,
    RouterLink
  ],
  templateUrl: './retention-run-detail.component.html',
  styleUrls: ['./retention-run-detail.component.scss']
})
export class RetentionRunDetailComponent implements OnInit, OnDestroy {
  readonly faArrowLeft = faArrowLeft;
  readonly faRotate = faRotate;
  readonly missingCompletionLabel = missingCompletionLabel;
  readonly triggerLabel = retentionTriggerLabel;
  readonly windowLabel = retentionWindowLabel;

  run: IRetentionRunDetail | null = null;
  notFound = false;
  /** Why the run could not be loaded, when it could not. */
  error: string | null = null;

  private runId = '';
  private routeSubscription?: Subscription;
  private request?: Subscription;

  constructor(private route: ActivatedRoute,
              private retentionRunService: RetentionRunService,
              private changeDetector: ChangeDetectorRef) {
  }

  ngOnInit(): void {
    this.routeSubscription = this.route.paramMap.subscribe(params => {
      this.runId = params.get('runId') ?? '';
      this.run = null;
      this.load();
    });
  }

  ngOnDestroy(): void {
    this.routeSubscription?.unsubscribe();
    this.request?.unsubscribe();
  }

  load(): void {
    this.request?.unsubscribe();
    this.notFound = false;
    this.error = null;

    this.request = this.retentionRunService.getRun(this.runId).subscribe({
      next: run => {
        this.run = run;
        this.changeDetector.markForCheck();
      },
      error: (error: HttpErrorResponse) => {
        this.run = null;
        // The API answers 400 for an id that is not a UUID. No run has such an id either.
        this.notFound = error.status === 404 || error.status === 400;
        this.error = error.message;
        this.changeDetector.markForCheck();
      }
    });
  }

  isCleanupActive(cleanup: IRetentionRunCleanup): boolean {
    return cleanup.services.some(service => service.pendingCount > 0);
  }
}
