import { Component, Input } from '@angular/core';
import { FontAwesomeModule } from '@fortawesome/angular-fontawesome';
import { faTriangleExclamation } from '@fortawesome/free-solid-svg-icons';

import { RetentionRunStatus } from '../../../interfaces/report/retention-run.interface';
import { RetentionRunStatusDisplay, retentionRunStatusDisplay } from '../../../interfaces/report/retention-run-display';

/** The status badge of a run, a cleanup or a service. */
@Component({
  selector: 'app-retention-run-status',
  imports: [FontAwesomeModule],
  templateUrl: './retention-run-status.component.html',
  styleUrls: ['./retention-run-status.component.scss']
})
export class RetentionRunStatusComponent {
  @Input({ required: true }) status!: RetentionRunStatus;
  /** The API's isActive: whether a service that is still expected to answer has yet to reply. */
  @Input({ required: true }) isActive!: boolean;

  readonly faTriangleExclamation = faTriangleExclamation;

  get display(): RetentionRunStatusDisplay {
    return retentionRunStatusDisplay(this.status, this.isActive);
  }

  /** A status turns Partial or Failed at the first failure, so on its own it does not say the work is over. */
  get isStillRunning(): boolean {
    return this.isActive && this.status !== 'InProgress';
  }
}
