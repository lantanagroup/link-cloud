import { Component, Inject, OnDestroy, OnInit } from '@angular/core';
import { DatePipe } from '@angular/common';
import { MAT_DIALOG_DATA, MatDialogConfig, MatDialogRef } from '@angular/material/dialog';
import { RouterLink } from '@angular/router';
import { FontAwesomeModule } from '@fortawesome/angular-fontawesome';
import { faXmark } from '@fortawesome/free-solid-svg-icons';
import { Subscription } from 'rxjs';

import { IReportEntry } from '../../../interfaces/report/report-entry.interface';
import {
  PatientReportingStatus,
  patientReportingStatusBadgeClass,
  patientReportingStatusLabel
} from '../../../interfaces/report/patient-reporting-status';
import { ErrorHandlingService } from '../../../services/error-handling.service';
import { ReportService } from '../../../services/gateway/report/report.service';

export interface FailedPatientsDialogData {
  facilityId: string;
  reportId: string;
  /**
   * The one failed patient to show, when the opener already has it. Without it the dialog loads the
   * report's failed patients itself.
   */
  entry?: IReportEntry;
  /** Offer a way to the report's patient list. Not for an opener that is already showing that list. */
  linkToReport?: boolean;
}

/**
 * How many failed patients the dialog loads. A report can have far more after an outage; the rest are
 * reached through the report's own patient list, which pages.
 */
export const FAILED_PATIENTS_PAGE_SIZE = 25;

/** The query parameter that opens a report's patient list already filtered by Reporting Status. */
export const REPORTING_STATUS_QUERY_PARAM = 'reportingStatus';

/** The id of the dialog's title, which gives the dialog its accessible name. */
export const FAILED_PATIENTS_DIALOG_TITLE_ID = 'failed-patients-dialog-title';

export function failedPatientsDialogConfig(data: FailedPatientsDialogData): MatDialogConfig<FailedPatientsDialogData> {
  return {
    width: '70vw',
    maxWidth: '900px',
    maxHeight: '85vh',
    panelClass: 'link-dialog-container',
    // The title is a plain element, so the dialog is named by pointing at it.
    ariaLabelledBy: FAILED_PATIENTS_DIALOG_TITLE_ID,
    data
  };
}

/**
 * Why a report's patients failed (LEGLINK-1236): the error each failing service reported, for one
 * patient or for the report's failed patients.
 *
 * Read only. Marking a failed patient Not Reportable belongs here too, and comes with LEGLINK-1229.
 */
@Component({
  selector: 'app-failed-patients-dialog',
  imports: [DatePipe, FontAwesomeModule, RouterLink],
  templateUrl: './failed-patients-dialog.component.html',
  styleUrl: './failed-patients-dialog.component.scss'
})
export class FailedPatientsDialogComponent implements OnInit, OnDestroy {
  faXmark = faXmark;

  readonly titleId = FAILED_PATIENTS_DIALOG_TITLE_ID;
  readonly failedLabel = patientReportingStatusLabel(PatientReportingStatus.Failed);
  readonly failedBadgeClass = patientReportingStatusBadgeClass(PatientReportingStatus.Failed);
  readonly reportQueryParams = { [REPORTING_STATUS_QUERY_PARAM]: PatientReportingStatus.Failed };

  entries: IReportEntry[] = [];
  /** How many of the report's patients failed, which can be more than the dialog shows. */
  totalCount = 0;
  loading = false;
  loadError = '';

  private loadSubscription?: Subscription;

  constructor(
    private dialogRef: MatDialogRef<FailedPatientsDialogComponent>,
    @Inject(MAT_DIALOG_DATA) public data: FailedPatientsDialogData,
    private reportService: ReportService,
    private errorHandlingService: ErrorHandlingService) { }

  get title(): string {
    return this.data.entry ? 'Patient Reporting Failure' : 'Critical Reporting Issues';
  }

  ngOnInit(): void {
    if (this.data.entry) {
      this.entries = [this.data.entry];
      this.totalCount = 1;
      return;
    }
    this.load();
  }

  ngOnDestroy(): void {
    this.loadSubscription?.unsubscribe();
  }

  load(): void {
    this.loadSubscription?.unsubscribe();
    this.loading = true;
    this.loadError = '';
    this.loadSubscription = this.reportService.searchReportEntries(
      this.data.facilityId,
      undefined,
      this.data.reportId,
      [PatientReportingStatus.Failed],
      undefined,
      'PatientId',
      'ascending',
      FAILED_PATIENTS_PAGE_SIZE,
      1
    ).subscribe({
      next: (page) => {
        this.entries = page.records;
        this.totalCount = page.metadata.totalCount;
        this.loading = false;
      },
      error: (error: unknown) => {
        this.entries = [];
        this.totalCount = 0;
        this.loadError = this.errorHandlingService.formatError(error, 'An unknown error occurred');
        this.loading = false;
      }
    });
  }

  close(): void {
    this.dialogRef.close();
  }
}
