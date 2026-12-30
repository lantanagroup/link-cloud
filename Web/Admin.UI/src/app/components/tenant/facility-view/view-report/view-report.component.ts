import { Component, OnInit } from '@angular/core';
import { Subscription, finalize } from 'rxjs';
import { CommonModule, Location } from '@angular/common';

import { ActivatedRoute, Router, RouterLink, RouterLinkActive } from "@angular/router";
import { FacilityViewService } from '../facility-view.service';
import { IMeasureReportSummary } from '../report-view.interface';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatIconModule } from '@angular/material/icon';
import { MatTabsModule } from '@angular/material/tabs';
import { PaginationMetadata } from 'src/app/models/pagination-metadata.model';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatDialog, MatDialogConfig, MatDialogModule } from '@angular/material/dialog';
import { ViewMeasureReportComponent } from '../view-measure-report/view-measure-report.component';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatTableDataSource, MatTableModule } from '@angular/material/table';
import { MatSortModule, Sort } from '@angular/material/sort';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';

import { FontAwesomeModule } from '@fortawesome/angular-fontawesome';
import {
  faArrowLeft,
  faFileArrowDown,
  faFileInvoice,
  faFileLines,
  faGears,
  faRotate,
  faSort,
  faSortDown,
  faSortUp,
  faXmark
} from '@fortawesome/free-solid-svg-icons';
import { LoadingService } from 'src/app/services/loading.service';
import { ChartColorService } from 'src/app/services/chart-color.service';
import { ErrorHandlingService } from 'src/app/services/error-handling.service';
import { DonutChartComponent } from 'src/app/components/core/donut-chart/donut-chart.component';
import { ViewReportTableCommandComponent } from './table-command/view-report-table-command.component';
import { AcquisitionLogService } from '../../acquisition-log/acquisition-log.service';
import {
  IDataAcquisitionLogStatistics
} from 'src/app/interfaces/data-acquisition/data-acquisition-log-statistics.interface';
import { ReportAnalysisComponent } from './report-analysis/report-analysis.component';
import { IReportSchedule } from '../../../../interfaces/report/report-schedule.interface';
import { ReportService } from '../../../../services/gateway/report/report.service';
import { IReportEntry, IReportEntrySummary } from '../../../../interfaces/report/report-entry.interface';
import {
  PATIENT_REPORTING_STATUS_CHART_COLORS,
  PATIENT_REPORTING_STATUS_OPTIONS,
  PatientReportingStatus,
  isFailedPatientReportingStatus,
  patientReportingStatusBadgeClass,
  patientReportingStatusFromLabel,
  patientReportingStatusLabel,
  toPatientReportingStatus
} from '../../../../interfaces/report/patient-reporting-status';
import { validationMessageCountLabel, validationOutcomeDisplay } from '../../../../interfaces/report/validation-outcome';
import {
  FailedPatientsDialogComponent,
  REPORTING_STATUS_QUERY_PARAM,
  failedPatientsDialogConfig
} from '../../../reports/failed-patients-dialog/failed-patients-dialog.component';
import {
  CriticalReportingIssuesComponent
} from '../../../reports/critical-reporting-issues/critical-reporting-issues.component';
import {
  canDownloadReport,
  isReportingPeriodOpen,
  reportStatusBadgeClass,
  reportStatusLabel
} from '../../../../interfaces/report/report-status';
import {
  downloadBlockedReason,
  retentionStatusBadgeClass,
  retentionStatusLabel,
  retentionStatusMessage
} from '../../../../interfaces/report/retention-status';

@Component({
  selector: 'app-view-report',
  imports: [
    CommonModule,
    FontAwesomeModule,
    FormsModule,
    MatDialogModule,
    MatToolbarModule,
    MatIconModule,
    MatPaginatorModule,
    MatTabsModule,
    MatButtonModule,
    MatTooltipModule,
    MatTableModule,
    MatSortModule,
    MatSelectModule,
    MatFormFieldModule,
    MatInputModule,
    RouterLink,
    RouterLinkActive,
    ViewReportTableCommandComponent,
    ReportAnalysisComponent,
    DonutChartComponent,
    CriticalReportingIssuesComponent
  ],
  templateUrl: './view-report.component.html',
  styleUrl: './view-report.component.scss'
})
export class ViewReportComponent implements OnInit {
  faXmark = faXmark;
  faRotate = faRotate;
  faArrowLeft = faArrowLeft;
  faFileArrowDown = faFileArrowDown;
  faFileInvoice = faFileInvoice;
  faFileLines = faFileLines;
  faSort = faSort;
  faSortUp = faSortUp;
  faSortDown = faSortDown;
  faGears = faGears;

  private readonly PAGE_SIZE_KEY = 'viewReportPageSize';
  facilityId: string = '';
  reportId: string = '';

  reportSummary: IReportSchedule | undefined;
  dataAcquisitionLogStatistics: IDataAcquisitionLogStatistics | undefined;
  queryAnalysisLoadFailed = false;
  queryAnalysisErrorDetail = '';
  private queryAnalysisSubscription?: Subscription;
  private reportEntriesSubscription?: Subscription;

  // Add summary data for donut charts
  reportEntrySummary: IReportEntrySummary | undefined;
  measureIpCountsData: Record<string, number> = {};
  // Stable colors per report type, persisted across refreshes via ChartColorService.
  measureIpColors: Record<string, string> = {};
  /** Patients per Reporting Status, keyed by the status label and in lifecycle order. */
  patientReportingStatusData: Record<string, number> = {};
  readonly patientReportingStatusColors = PATIENT_REPORTING_STATUS_CHART_COLORS;
  /**
   * How many of the report's patients failed, from the patient summary: the single-report call does
   * not count them. Above zero, the report shows its critical reporting issues indicator.
   */
  failedPatientCount = 0;

  defaultPageNumber: number = 0
  defaultPageSize: number = 10;
  sortBy: string | null = null;
  sortOrder: 'ascending' | 'descending' | null = null;
  measureReports: IMeasureReportSummary[] = [];
  paginationMetadata: PaginationMetadata = new PaginationMetadata;
  displayedColumns: string[] = ['id', 'measure', 'resourceCount', 'patientReportingStatus', 'validation', 'submitReportDateTime', 'action'];
  dataSource = new MatTableDataSource<IReportEntry>([]);

  //filters
  patientFilter: string = '';
  reportFilter: string = '';
  selectedMeasureFilter: string = 'any';
  selectedPatientReportingStatuses: PatientReportingStatus[] = [];
  measures: string[] = [];
  readonly patientReportingStatuses = PATIENT_REPORTING_STATUS_OPTIONS;
  // Reporting Status display comes from the shared map; bound as fields so the template can call them.
  readonly reportingStatusLabel = patientReportingStatusLabel;
  readonly reportingStatusBadgeClass = patientReportingStatusBadgeClass;
  readonly isFailedReportingStatus = isFailedPatientReportingStatus;
  // The validation result is shown beside the Reporting Status, not as part of it.
  readonly validationOutcome = validationOutcomeDisplay;
  readonly validationMessageCount = validationMessageCountLabel;
  // Schedule status display comes from the shared map; bound as fields so the template
  // can call them.
  // The report's lifecycle status. See interfaces/report/report-status.ts.
  readonly statusLabel = reportStatusLabel;
  readonly statusBadgeClass = reportStatusBadgeClass;

  constructor(
    private location: Location,
    private route: ActivatedRoute,
    private router: Router,
    private dialog: MatDialog,
    private facilityViewService: FacilityViewService,
    private acquisitionLogService: AcquisitionLogService,
    private loadingService: LoadingService,
    private reportService: ReportService,
    private chartColorService: ChartColorService,
    private errorHandlingService: ErrorHandlingService) { }

  ngOnInit(): void {
    const savedPageSize = localStorage.getItem(this.PAGE_SIZE_KEY);
    if (savedPageSize) {
      this.defaultPageSize = +savedPageSize;
    }
    this.paginationMetadata.pageSize = this.defaultPageSize;

    this.facilityId = this.route.snapshot.paramMap.get('facilityId') || '';
    this.reportId = this.route.snapshot.paramMap.get('reportId') || '';
    // A report listing opens the report on its failed patients by naming the status in the address.
    const requestedStatus = toPatientReportingStatus(
      this.route.snapshot.queryParamMap.get(REPORTING_STATUS_QUERY_PARAM));
    if (requestedStatus) {
      this.selectedPatientReportingStatuses = [requestedStatus];
    }
    this.loadReportSchedule();
    this.loadReportEntries();
    this.loadReportEntrySummary();
  }

  ngOnDestroy(): void {
    this.queryAnalysisSubscription?.unsubscribe();
    this.reportEntriesSubscription?.unsubscribe();
  }

  loadReportSchedule(): void {
    this.loadingService.show();
    this.reportService.getReportSchedule(this.reportId)
      .subscribe({
        next: (data) => {
          this.reportSummary = data;
          // Populate measures from report types
          if (data.reportTypes && data.reportTypes.length > 0) {
            this.measures = data.reportTypes;
          }
          this.loadingService.hide();
        },
        error: (error) => {
          console.error('Error loading report schedule:', error);
          this.loadingService.hide();
        }
      });
  }

  loadReportEntries(): void {
    // Only the latest request may fill the table, so an earlier one still running is canceled.
    this.reportEntriesSubscription?.unsubscribe();
    this.loadingService.show();

    // Build filter parameters
    const patientId = this.patientFilter || undefined;
    const reportScheduleId = this.reportFilter || this.reportId;
    const patientReportingStatuses = this.selectedPatientReportingStatuses.length > 0
      ? this.selectedPatientReportingStatuses
      : undefined;

    const reportType = this.selectedMeasureFilter !== 'any'
      ? this.selectedMeasureFilter
      : undefined;

    this.reportEntriesSubscription = this.reportService.searchReportEntries(
      this.facilityId,
      patientId,
      reportScheduleId,
      patientReportingStatuses,
      reportType,
      this.sortBy || undefined,
      this.sortOrder || undefined,
      this.paginationMetadata.pageSize || this.defaultPageSize,
      (this.paginationMetadata.pageNumber || this.defaultPageNumber) + 1 // API uses 1-based indexing
    ).subscribe({
      next: (data) => {
        this.dataSource.data = data.records;
        this.paginationMetadata = {
          pageSize: data.metadata.pageSize,
          pageNumber: data.metadata.pageNumber - 1, // Convert to 0-based for mat-paginator
          totalCount: data.metadata.totalCount,
          totalPages: data.metadata.totalPages
        };
        this.loadingService.hide();
      },
      error: (error) => {
        console.error('Error loading report entries:', error);
        this.loadingService.hide();
      }
    });
  }

  loadReportEntrySummary(): void {
    this.reportService.getReportEntrySummary(this.reportId)
      .subscribe({
        next: (data) => {
          this.reportEntrySummary = data;
          this.measureIpCountsData = data.reportTypeCounts;
          this.measureIpColors = this.chartColorService.getColorMap(
            'measure-report-type',
            Object.keys(data.reportTypeCounts)
          );
          const statusCounts = data.patientReportingStatusCounts ?? {};
          this.failedPatientCount = statusCounts[PatientReportingStatus.Failed] ?? 0;
          // Lifecycle order rather than alphabetical, so the chart reads from first stage to last. A
          // status this build does not know keeps its own name and goes last.
          const knownStatuses: string[] = PATIENT_REPORTING_STATUS_OPTIONS;
          this.patientReportingStatusData = Object.fromEntries([
            ...knownStatuses.filter(status => statusCounts[status] > 0),
            ...Object.keys(statusCounts).filter(status => !knownStatuses.includes(status) && statusCounts[status] > 0)
          ].map(status => [patientReportingStatusLabel(status), statusCounts[status]] as const));
        },
        error: (error) => {
          console.error('Error loading report entry summary:', error);
        }
      });
  }

  onSelectReport(measureReport: IReportEntry): void {

    const dialogConfig = new MatDialogConfig();
    dialogConfig.minWidth = '90vw';
    dialogConfig.maxHeight = '85vh';
    dialogConfig.panelClass = 'link-dialog-container';
    dialogConfig.data = {
      dialogTitle: 'Measure Report Details',
      viewOnly: false,
      facilityId: this.facilityId,
      measureReport: measureReport,
      // The dialog has no schedule of its own, and its download reads data a cleanup removes.
      retentionStatus: this.reportSummary?.retentionStatus
    };

    this.dialog.open(ViewMeasureReportComponent, dialogConfig);
  }

  /** Shows why one patient failed. */
  onViewFailure(entry: IReportEntry): void {
    this.dialog.open(FailedPatientsDialogComponent, failedPatientsDialogConfig({
      facilityId: this.facilityId,
      reportId: this.reportId,
      entry
    }));
  }

  /** Narrows the patient list to the failed patients, each of which opens its own error. */
  onShowFailedPatients(): void {
    this.selectedPatientReportingStatuses = [PatientReportingStatus.Failed];
    this.paginationMetadata.pageNumber = 0;
    this.loadReportEntries();
  }

  get reportDownloadUrl(): string | null {
    if (this.downloadBlockedReason) return null;
    return this.facilityViewService.getReportDownloadUrl(this.facilityId, this.reportId);
  }

  /** What happened to the report's clinical data, or an empty string when nothing has. */
  get retentionMessage(): string {
    return retentionStatusMessage(this.reportSummary?.retentionStatus);
  }

  get retentionLabel(): string {
    return retentionStatusLabel(this.reportSummary?.retentionStatus);
  }

  get retentionBadgeClass(): string {
    return retentionStatusBadgeClass(this.reportSummary?.retentionStatus);
  }

  /** Why the report download is unavailable, or an empty string when it is available. */
  get downloadBlockedReason(): string {
    const retentionReason = downloadBlockedReason(this.reportSummary?.retentionStatus);
    const completed = !!this.reportSummary && canDownloadReport(this.reportSummary);
    return retentionReason || (completed ? '' : 'Unavailable: this report has not completed.');
  }

  /** Whether to say the report is still inside its reporting period, under a Pending status. */
  get reportingPeriodOpen(): boolean {
    return !!this.reportSummary && isReportingPeriodOpen(this.reportSummary);
  }

  clearFilters(): void {
    this.patientFilter = '';
    this.reportFilter = '';
    this.selectedMeasureFilter = 'any';
    this.selectedPatientReportingStatuses = [];
    this.paginationMetadata.pageNumber = 0;
    this.sortBy = null;
    this.sortOrder = null;
    this.loadReportEntries();
  }

  onRefresh(): void {
    this.loadReportSchedule();
    this.loadReportEntries();
    this.loadReportEntrySummary();
  }

  onPatientIdChange(): void {
    this.paginationMetadata.pageNumber = 0;
    this.loadReportEntries();
  }

  onReportIdChange(): void {
    this.paginationMetadata.pageNumber = 0;
    this.loadReportEntries();
  }

  onPatientReportingStatusFilterChange(): void {
    this.paginationMetadata.pageNumber = 0;
    this.loadReportEntries();
  }

  onMeasureFilterChange(event: any): void {
    this.paginationMetadata.pageNumber = 0;
    this.loadReportEntries();
  }

  onPageChange(event: PageEvent): void {
    this.paginationMetadata.pageSize = event.pageSize;
    this.paginationMetadata.pageNumber = event.pageIndex;
    localStorage.setItem(this.PAGE_SIZE_KEY, event.pageSize.toString());
    this.loadReportEntries();
  }

  onSortChange(sort: Sort): void {
    if (sort.direction) {
      // Map UI column names to API field names
      const sortFieldMap: Record<string, string> = {
        'id': 'PatientId',
        'patientReportingStatus': 'PatientReportingStatus',
        'submitReportDateTime': 'SubmitReportDateTime'
      };

      this.sortBy = sortFieldMap[sort.active] ?? null;
      this.sortOrder = sort.direction === 'asc' ? 'ascending' : 'descending';
    } else {
      this.sortBy = null;
      this.sortOrder = null;
    }
    this.paginationMetadata.pageNumber = 0;
    this.loadReportEntries();
  }

  onViewQueryAnalysis(): void {
    // Only the latest request may update the tab, so an earlier one still running is canceled.
    this.queryAnalysisSubscription?.unsubscribe();
    this.queryAnalysisLoadFailed = false;
    this.queryAnalysisErrorDetail = '';
    this.loadingService.show();
    this.queryAnalysisSubscription = this.acquisitionLogService.getAcquisitionLogStatistics(this.reportId)
      .pipe(finalize(() => this.loadingService.hide()))
      .subscribe({
        next: (response: IDataAcquisitionLogStatistics) => {
          this.dataAcquisitionLogStatistics = response;
        },
        error: (error: unknown) => {
          console.error('Error loading acquisition log statistics:', error);
          // Drop any earlier result so the tab never shows numbers the server did not just return.
          this.dataAcquisitionLogStatistics = undefined;
          this.queryAnalysisErrorDetail = this.errorHandlingService.formatError(error, 'An unknown error occurred');
          this.queryAnalysisLoadFailed = true;
        }
      });
  }

  onTabSelected(event: any): void {
    if (event === 1) {
      this.onViewQueryAnalysis();
    }
  }

  onPatientReportingStatusSliceSelected(label: string): void {
    const status = patientReportingStatusFromLabel(label);
    if (status === null) {
      return;
    }

    this.selectedPatientReportingStatuses = [status];
    this.paginationMetadata.pageNumber = 0;
    this.loadReportEntries();
  }

  getTotalResourceCount(measureReports: any[]): number {
    if (!measureReports || measureReports.length === 0) {
      return 0;
    }

    return measureReports.reduce((total, report) => {
      if (report.resourceCount) {
        const resourceCount = Object.values(report.resourceCount).reduce((sum: number, count) => sum + (count as number), 0);
        return total + resourceCount;
      }
      return total;
    }, 0);
  }

  navBack(): void {
    this.location.back();
  }
}
