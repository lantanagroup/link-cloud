import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectorRef, Component, OnDestroy, OnInit } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';

import {
  IRetentionRunConflict,
  IRetentionRunStarted,
  IRetentionSettings
} from '../../../interfaces/report/retention-run.interface';
import {
  isShorterRetentionWindow,
  parseRetentionWindow,
  RetentionWindowUnit,
  retentionWindowLabel
} from '../../../interfaces/report/retention-run-display';
import { RetentionRunService } from '../../../services/gateway/report/retention-run.service';

/** Asks for the retention window and confirms a manual cleanup. Closes with the run it started. */
@Component({
  selector: 'app-retention-run-request-dialog',
  imports: [
    DatePipe,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    ReactiveFormsModule,
    RouterLink
  ],
  templateUrl: './retention-run-request-dialog.component.html',
  styleUrls: ['./retention-run-request-dialog.component.scss']
})
export class RetentionRunRequestDialogComponent implements OnInit, OnDestroy {
  readonly windowLabel = retentionWindowLabel;
  readonly form = this.formBuilder.nonNullable.group({
    count: [1],
    unit: ['M' as RetentionWindowUnit]
  });

  settings: IRetentionSettings | null = null;
  loadError: string | null = null;
  submitting = false;

  /** Set when the API answered that no report was eligible. */
  nothingEligible: IRetentionRunStarted | null = null;
  /** Set when another run refused this one. */
  conflict: IRetentionRunConflict | null = null;
  submitError: string | null = null;
  /** True when the failure does not say whether the run was recorded. */
  mayHaveStarted = false;

  private readonly subscriptions = new Subscription();

  constructor(private formBuilder: FormBuilder,
              private dialogRef: MatDialogRef<RetentionRunRequestDialogComponent, IRetentionRunStarted>,
              private retentionRunService: RetentionRunService,
              private changeDetector: ChangeDetectorRef) {
  }

  ngOnInit(): void {
    this.subscriptions.add(this.form.controls.unit.valueChanges.subscribe(() => this.limitCount()));
    // An answer is about the window it was asked for, so it goes away with the first change.
    this.subscriptions.add(this.form.valueChanges.subscribe(() => this.clearAnswer()));
    this.loadSettings();
  }

  ngOnDestroy(): void {
    this.subscriptions.unsubscribe();
  }

  /** The chosen window as an ISO-8601 duration. */
  get window(): string {
    const { count, unit } = this.form.getRawValue();

    return `P${count}${unit}`;
  }

  get maxCount(): number {
    if (!this.settings) {
      return 1;
    }

    return this.form.controls.unit.value === 'M' ? this.settings.maxMonths : this.settings.maxDays;
  }

  get isShorterThanConfigured(): boolean {
    return this.form.valid && isShorterRetentionWindow(this.window, this.settings?.window ?? null);
  }

  loadSettings(): void {
    this.loadError = null;

    this.subscriptions.add(this.retentionRunService.getSettings().subscribe({
      next: settings => {
        this.settings = settings;
        const configured = parseRetentionWindow(settings.window);
        if (configured) {
          this.form.setValue(configured);
        }
        this.limitCount();
        this.changeDetector.markForCheck();
      },
      error: (error: HttpErrorResponse) => {
        this.loadError = error.message;
        this.changeDetector.markForCheck();
      }
    }));
  }

  submit(): void {
    if (this.submitting || this.form.invalid || !this.settings?.window) {
      return;
    }

    this.clearAnswer();
    this.setSubmitting(true);

    this.subscriptions.add(this.retentionRunService.start(this.window).subscribe({
      next: started => {
        this.setSubmitting(false);
        if (started.runId) {
          this.dialogRef.close(started);
          return;
        }

        this.nothingEligible = started;
        this.changeDetector.markForCheck();
      },
      error: (error: HttpErrorResponse) => {
        this.setSubmitting(false);
        this.showFailure(error);
        this.changeDetector.markForCheck();
      }
    }));
  }

  private showFailure(error: HttpErrorResponse): void {
    // The error interceptor has already left the page.
    if (error.status === 401 || error.status === 403) {
      this.dialogRef.close();
      return;
    }

    if (error.status === 409 && error.error?.activeRunId) {
      this.conflict = error.error as IRetentionRunConflict;
      return;
    }

    this.submitError = error.message;
    // A timeout has no status. A run can also be recorded before the server fails to send its requests.
    this.mayHaveStarted = !error.status || error.status >= 500;
  }

  private limitCount(): void {
    const count = this.form.controls.count;
    count.setValidators([
      Validators.required,
      Validators.pattern(/^\d+$/),
      Validators.min(1),
      Validators.max(this.maxCount)
    ]);
    count.updateValueAndValidity();
  }

  private clearAnswer(): void {
    this.nothingEligible = null;
    this.conflict = null;
    this.submitError = null;
    this.mayHaveStarted = false;
  }

  // Escape or a click outside must not hide the answer of a request that is on its way.
  private setSubmitting(submitting: boolean): void {
    this.submitting = submitting;
    this.dialogRef.disableClose = submitting;
  }
}
