import { Directive, OnDestroy, ViewChild, inject } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { PageEvent } from '@angular/material/paginator';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatSort, Sort } from '@angular/material/sort';
import { MatTableDataSource } from '@angular/material/table';
import { faBan, faRotate, faRotateRight } from '@fortawesome/free-solid-svg-icons';
import { Subject, Subscription } from 'rxjs';
import { debounceTime, distinctUntilChanged, take } from 'rxjs/operators';

import { AlertDialogComponent } from '../core/alert-dialog/alert-dialog.component';
import { DeleteConfirmationDialogComponent } from '../core/delete-confirmation-dialog/delete-confirmation-dialog.component';
import { ResubmitDialogComponent } from '../tenant/facility-view/resubmit-dialog.component';
import {
  FailedPatientsDialogComponent,
  failedPatientsDialogConfig
} from './failed-patients-dialog/failed-patients-dialog.component';
import { IReportSchedule } from '../../interfaces/report/report-schedule.interface';
import { IFacilityConfigModel } from '../../interfaces/tenant/facility-config-model.interface';
import {
  REPORT_STATUS_OPTIONS,
  canAbortReport,
  canCleanUpReport,
  canRerunReport,
  canRestoreReport,
  isReportingPeriodOpen,
  reportRestoreBlockedReason,
  reportStatusBadgeClass,
  reportStatusLabel
} from '../../interfaces/report/report-status';
import {
  rerunBlockedReason as retentionRerunBlockedReason,
  retentionStatusBadgeClass,
  retentionStatusLabel
} from '../../interfaces/report/retention-status';
import { PaginationMetadata } from '../../models/pagination-metadata.model';
import { AggregationService } from '../../services/gateway/aggregation/aggregation.service';
import { ReportService } from '../../services/gateway/report/report.service';
import { TenantService } from '../../services/gateway/tenant/tenant.service';
import { LoadingService } from '../../services/loading.service';

/** Why a report cannot be rerun once its facility is soft-deleted. Tenant answers such a rerun with a 404. */
export const FACILITY_DELETED_RERUN_BLOCKED_REASON = 'This report cannot be rerun: its facility has been deleted.';

/** Why a report cannot be rerun when Tenant has no such facility at all. Tenant answers that with a 404 too. */
export const FACILITY_MISSING_RERUN_BLOCKED_REASON = 'This report cannot be rerun: its facility no longer exists.';

/** What the grid knows about a facility that has reports on the page. */
interface KnownFacility {
  /** How the grid shows the facility. */
  label: string;
  /** Why the facility's reports cannot be rerun, or an empty string when nothing is known against it. */
  rerunBlockedReason: string;
  /**
   * Whether Tenant has been asked about the facility since the grid was last refreshed. A facility that has
   * only its label, kept from before a refresh, is still asked about.
   */
  asked: boolean;
}

/**
 * The report schedule grid shared by the reports dashboard and the facility view.
 *
 * The two pages show the same rows with the same filters, sorting, paging and row actions;
 * they differ only in which facility they scope to and whether the page size is remembered.
 * Everything else lived twice and had begun to drift -- the dashboard's sort map knew about
 * IsDeleted and the facility view's did not, and its soft-delete handler took a status
 * argument it never used.
 *
 * Declared @Directive() because an abstract class using Angular features (ViewChild,
 * lifecycle hooks, inject) needs Angular metadata even though it is never instantiated.
 */
@Directive()
export abstract class ReportScheduleGridBase implements OnDestroy {
  @ViewChild(MatSort, { static: false }) sort!: MatSort;

  protected readonly reportService = inject(ReportService);
  protected readonly loadingService = inject(LoadingService);
  protected readonly aggregationService = inject(AggregationService);
  protected readonly tenantService = inject(TenantService);
  protected readonly dialog = inject(MatDialog);
  protected readonly snackBar = inject(MatSnackBar);

  faRotate = faRotate;
  faRotateRight = faRotateRight;
  faBan = faBan;

  defaultPageNumber = 0;
  defaultPageSize = 10;
  paginationMetadata: PaginationMetadata = new PaginationMetadata();

  dataSource = new MatTableDataSource<IReportSchedule>([]);
  reportSchedules: IReportSchedule[] = [];
  highlightedRowIds = new Set<string>();
  protected pendingHighlight = false;

  showDeleted = false;

  // Filters
  reportIdFilter = '';
  statusFilters: string[] = [];
  frequencyFilter = '';
  reportStartDateFilter: Date | null = null;
  reportEndDateFilter: Date | null = null;
  createDateFilter: Date | null = null;

  // The report's lifecycle status and what each row offers, all from interfaces/report/report-status.ts.
  // Each rule takes the row: Pending alone does not say whether a report can be aborted or cleaned up.
  readonly statusOptions = REPORT_STATUS_OPTIONS;
  readonly statusLabel = reportStatusLabel;
  readonly statusBadgeClass = reportStatusBadgeClass;
  readonly isReportingPeriodOpen = isReportingPeriodOpen;
  readonly canRerun = canRerunReport;
  readonly canAbort = canAbortReport;
  readonly canCleanUp = canCleanUpReport;
  readonly canRestore = canRestoreReport;
  readonly restoreBlockedReason = reportRestoreBlockedReason;
  readonly retentionLabel = retentionStatusLabel;
  readonly retentionBadgeClass = retentionStatusBadgeClass;
  readonly frequencyOptions = ['Monthly', 'Weekly', 'Daily', 'Adhoc'];

  currentSortBy = 'CreateDate';
  currentSortOrder = 1; // 1 = Descending, 0 = Ascending

  protected reportIdSubject = new Subject<string>();
  protected reportIdSubscription: Subscription | undefined;
  protected subscription: Subscription | undefined;
  private searchSubscription: Subscription | undefined;
  protected refreshTimeoutId: ReturnType<typeof setTimeout> | null = null;

  /** localStorage key for the remembered page size, or null to not remember it. */
  protected pageSizeStorageKey: string | null = null;

  /** The facility to scope the query to: fixed for a facility view, a filter on the dashboard. */
  protected abstract get facilityFilter(): string | undefined;

  /** Whether to ask for stuck reports only. Off unless a page offers the filter. */
  protected get stuckFilter(): boolean {
    return false;
  }

  // Facility id -> what the grid knows about it. Filled as pages load, so each facility is looked up once.
  private readonly facilities = new Map<string, KnownFacility>();
  // The facility lookups still on their way. A refresh cancels them, so an answer from before it cannot
  // overwrite what Tenant says afterwards.
  private facilityLookups = new Subscription();

  /** The facility as people know it: its NHSN Org ID and name when the org id is set, otherwise its id. */
  facilityLabel(facilityId: string): string {
    return this.facilities.get(facilityId)?.label ?? facilityId;
  }

  /**
   * Why the report cannot be rerun, or an empty string when it can.
   *
   * A rerun reads the report's clinical data and is sent to the report's facility, so it is refused once
   * either is gone. The report's own deleted flag does not cover the facility: a report restored on its own
   * is no longer deleted while its facility still is. Only what Tenant has answered counts against a
   * facility, so a lookup that is still on its way, or that failed, leaves the rerun available.
   */
  /**
   * Opens the errors behind a report's critical reporting issues indicator: why its patients failed.
   * The dialog loads them itself, so the list never carries an error message per row.
   */
  onViewFailedPatients(report: Pick<IReportSchedule, 'id' | 'facilityId'>): void {
    this.dialog.open(FailedPatientsDialogComponent, failedPatientsDialogConfig({
      facilityId: report.facilityId,
      reportId: report.id,
      linkToReport: true
    }));
  }

  rerunBlockedReason(report: Pick<IReportSchedule, 'facilityId' | 'retentionStatus'>): string {
    return retentionRerunBlockedReason(report.retentionStatus)
      || (this.facilities.get(report.facilityId)?.rerunBlockedReason ?? '');
  }

  /** Records a facility Tenant has just returned to the page, so the grid does not ask about it again. */
  protected rememberFacility(facility: IFacilityConfigModel): void {
    this.facilities.set(facility.facilityId, {
      label: ReportScheduleGridBase.labelFor(facility),
      rerunBlockedReason: facility.isDeleted ? FACILITY_DELETED_RERUN_BLOCKED_REASON : '',
      asked: true
    });
  }

  /**
   * Keeps the label of a facility the page loaded earlier, without trusting what it knew about the facility
   * then. The grid still asks Tenant, because the facility may have been deleted or restored since.
   */
  protected rememberFacilityLabel(facility: IFacilityConfigModel): void {
    this.facilities.set(facility.facilityId, {
      label: ReportScheduleGridBase.labelFor(facility),
      rerunBlockedReason: '',
      asked: false
    });
  }

  static labelFor(facility: IFacilityConfigModel): string {
    if (!facility.nhsnOrgId) {
      return facility.facilityId;
    }

    return facility.facilityName ? `${facility.nhsnOrgId} / ${facility.facilityName}` : facility.nhsnOrgId;
  }

  // Asks Tenant about each facility on the page it hasn't seen yet. The list search is used rather than a
  // get by id because it includes deleted facilities and answers an unknown one with an empty page,
  // not a 404 and its error toast.
  private labelUnknownFacilities(records: IReportSchedule[]): void {
    const unknown = [...new Set(records.map(r => r.facilityId))]
      .filter(id => !!id && !this.facilities.get(id)?.asked);

    for (const facilityId of unknown) {
      // Claimed before the answer arrives, so a quick reload doesn't ask twice. A label kept from before a
      // refresh stays until Tenant answers.
      const label = this.facilities.get(facilityId)?.label ?? facilityId;
      this.facilities.set(facilityId, { label, rerunBlockedReason: '', asked: true });

      const lookup = this.tenantService.listFacilities(facilityId, '', '', '', 'FacilityId', 0, 1, 0, true).subscribe({
        next: page => {
          const found = page?.records ?? [];
          const facility = found.find(f => f.facilityId === facilityId);
          if (facility) {
            this.rememberFacility(facility);
          } else if (found.length === 0) {
            // Tenant has no such facility, deleted or not. A page that holds some other record says nothing
            // about this one, so it is left as claimed.
            this.facilities.set(facilityId, {
              label: facilityId,
              rerunBlockedReason: FACILITY_MISSING_RERUN_BLOCKED_REASON,
              asked: true
            });
          }
        },
        // Not asked, as far as the next page load is concerned, so it tries again.
        error: () => this.facilities.set(facilityId, { label, rerunBlockedReason: '', asked: false })
      });
      this.facilityLookups.add(lookup);
    }
  }

  ngOnDestroy(): void {
    this.reportIdSubscription?.unsubscribe();
    this.subscription?.unsubscribe();
    // A search still on its way would otherwise fill a grid nobody can see.
    this.searchSubscription?.unsubscribe();
    this.facilityLookups.unsubscribe();
    this.clearPendingRefresh();
  }

  /** Cancels a queued post-resubmit refresh, if one is waiting. */
  protected clearPendingRefresh(): void {
    if (this.refreshTimeoutId !== null) {
      clearTimeout(this.refreshTimeoutId);
      this.refreshTimeoutId = null;
    }
  }

  /** Debounces report-id keystrokes into a reload. Call from ngOnInit. */
  protected watchReportIdFilter(): void {
    this.reportIdSubscription = this.reportIdSubject
      .pipe(debounceTime(300), distinctUntilChanged())
      .subscribe(() => {
        this.paginationMetadata.pageNumber = 0;
        this.loadReportSchedules();
      });
  }

  /** Restores the remembered page size and seeds the pagination metadata. Call from ngOnInit. */
  protected initPagination(): void {
    if (this.pageSizeStorageKey) {
      const saved = localStorage.getItem(this.pageSizeStorageKey);
      const parsed = saved ? +saved : 0;
      if (parsed > 0) {
        this.defaultPageSize = parsed;
      }
    }

    this.paginationMetadata.pageNumber = this.defaultPageNumber;
    this.paginationMetadata.pageSize = this.defaultPageSize;
    this.paginationMetadata.totalCount = 0;
    this.paginationMetadata.totalPages = 0;
  }

  getColumns(): string[] {
    const cols = ['id', 'facilityId', 'reportStartDate', 'createDate', 'frequency', 'reportTypes',
      'patientsInCensus', 'patientsInIP', 'status', 'action', 'delete'];
    if (this.showDeleted) {
      cols.push('isDeleted');
    }
    return cols;
  }

  loadReportSchedules(): void {
    if (!this.pendingHighlight) {
      this.highlightedRowIds = new Set();
    }
    this.loadingService.isLoading.next(true);

    // The picker yields midnight, which would exclude everything later that day.
    const reportEndDateNormalized = this.reportEndDateFilter
      ? new Date(this.reportEndDateFilter.getFullYear(), this.reportEndDateFilter.getMonth(),
        this.reportEndDateFilter.getDate(), 23, 59, 59, 999)
      : undefined;

    // Only the latest search may fill the grid. Without this, a slower earlier search that answers last
    // would show its rows under filters that have since changed.
    this.searchSubscription?.unsubscribe();
    this.searchSubscription = this.reportService.searchReportSchedules(
      this.facilityFilter,
      this.frequencyFilter || undefined,
      undefined,
      this.reportStartDateFilter ?? undefined,
      reportEndDateNormalized,
      this.statusFilters.length > 0 ? this.statusFilters : undefined,
      undefined,
      this.showDeleted,
      this.currentSortBy,
      this.currentSortOrder,
      Math.max(1, this.paginationMetadata.pageSize || this.defaultPageSize),
      this.paginationMetadata.pageNumber + 1, // API expects 1-based indexing
      this.createDateFilter ?? undefined,
      this.reportIdFilter || undefined,
      this.stuckFilter
    ).subscribe({
      next: (data) => {
        this.reportSchedules = data.records;
        this.dataSource.data = this.reportSchedules;
        this.labelUnknownFacilities(data.records);
        this.paginationMetadata = data.metadata;
        this.paginationMetadata.pageNumber = data.metadata.pageNumber - 1; // Convert back to 0-based
        this.loadingService.isLoading.next(false);
        if (this.pendingHighlight && data.records.length > 0) {
          this.pendingHighlight = false;
          this.highlightedRowIds = new Set([data.records[0].id]);
        }
      },
      error: (error) => {
        console.error('Error loading report schedules:', error);
        this.loadingService.isLoading.next(false);
      }
    });
  }

  onReportIdInput(value: string): void {
    this.reportIdFilter = value;
    this.reportIdSubject.next(value);
  }

  applyFilters(): void {
    this.paginationMetadata.pageNumber = 0;
    this.loadReportSchedules();
  }

  clearFilters(): void {
    this.reportIdFilter = '';
    this.statusFilters = [];
    this.frequencyFilter = '';
    this.reportStartDateFilter = null;
    this.reportEndDateFilter = null;
    this.createDateFilter = null;
    this.paginationMetadata.pageNumber = 0;
    this.loadReportSchedules();
  }

  hasActiveFilters(): boolean {
    return !!(this.reportIdFilter || this.statusFilters.length > 0 || this.frequencyFilter ||
      this.reportStartDateFilter || this.reportEndDateFilter || this.createDateFilter);
  }

  onShowDeletedChange(): void {
    this.paginationMetadata.pageNumber = 0;
    this.loadReportSchedules();
  }

  // An explicit refresh also re-asks Tenant about each facility, so a changed NHSN Org ID shows up, and so
  // does a facility deleted or restored since.
  onRefresh(): void {
    this.facilityLookups.unsubscribe();
    this.facilityLookups = new Subscription();
    this.facilities.clear();
    this.reseedFacilityLabels();
    this.loadReportSchedules();
  }

  /**
   * Keeps the labels of facilities the page already holds after the cache is cleared, with
   * rememberFacilityLabel, so they do not fall back to the facility id while Tenant is asked again. None by
   * default.
   */
  protected reseedFacilityLabels(): void {
  }

  onPageChange(event: PageEvent): void {
    this.paginationMetadata.pageNumber = event.pageIndex;
    if (event.pageSize > 0) {
      this.paginationMetadata.pageSize = event.pageSize;
      this.defaultPageSize = event.pageSize;
      if (this.pageSizeStorageKey) {
        localStorage.setItem(this.pageSizeStorageKey, event.pageSize.toString());
      }
    }
    this.loadReportSchedules();
  }

  onSortChange(sort: Sort): void {
    if (sort.active && sort.direction) {
      // Map UI column names to API field names
      const sortFieldMap: { [key: string]: string } = {
        'id': 'Id',
        'facilityId': 'FacilityId',
        'reportStartDate': 'ReportStartDate',
        'createDate': 'CreateDate',
        'frequency': 'Frequency',
        'status': 'ReportStatus',
        'stuckSince': 'StuckSince',
        'isDeleted': 'IsDeleted'
      };

      this.currentSortBy = sortFieldMap[sort.active] || 'CreateDate';
      this.currentSortOrder = sort.direction === 'desc' ? 1 : 0;
    } else {
      this.currentSortBy = 'CreateDate';
      this.currentSortOrder = 1;
    }

    this.paginationMetadata.pageNumber = 0;
    this.loadReportSchedules();
  }

  /**
   * Returns the grid to its default order, newest first, without loading it: the caller reloads.
   * The sort headers are told directly, not through MatSort.sort(), which would announce the change and
   * load the list a second time.
   */
  protected resetSort(): void {
    this.currentSortBy = 'CreateDate';
    this.currentSortOrder = 1;
    if (this.sort) {
      this.sort.active = '';
      this.sort.direction = '';
    }
  }

  onResubmit(reportId: string, facilityId: string): void {
    const dialogRef = this.dialog.open(ResubmitDialogComponent, {
      width: '420px',
      data: { facilityId, reportId }
    });

    dialogRef.afterClosed().subscribe(result => {
      if (!result) {
        // user cancelled dialog
        return;
      }

      const { bypassSubmission, reportId: resubmitReportId } = result;

      this.tenantService.regenerateReport(facilityId, resubmitReportId, bypassSubmission)
        .subscribe({
          next: () => {
            this.snackBar.open('Report rerun requested. The list will refresh in 3 seconds…', '', {
              duration: 3000,
              horizontalPosition: 'end',
              verticalPosition: 'top',
              panelClass: 'resubmit-snackbar'
            });
            // Two resubmits inside the delay would leave the first timer pending and
            // untracked, since only the last id is kept -- and ngOnDestroy clears only that
            // one, so the orphan fires loadReportSchedules() after the component is gone.
            this.clearPendingRefresh();
            this.refreshTimeoutId = setTimeout(() => {
              this.refreshTimeoutId = null;
              this.paginationMetadata.pageNumber = 0;
              this.currentSortBy = 'CreateDate';
              this.currentSortOrder = 1;
              this.sort?.sort({ id: '', start: 'asc', disableClear: false });
              this.pendingHighlight = true;
              this.loadReportSchedules();
            }, 3000);
          },
          error: err => {
            // The tenant service already ran this through ErrorHandlingService, so message is sanitized.
            console.error('Rerun failed:', err?.message ?? 'unknown error');
            this.snackBar.open('Failed to rerun report. Please try again.', '', {
              duration: 3500,
              horizontalPosition: 'end',
              verticalPosition: 'top',
              panelClass: 'error-snackbar'
            });
          }
        });
    });
  }

  onAbortReport(reportScheduleId: string): void {
    const dialogRef = this.dialog.open(DeleteConfirmationDialogComponent, {
      width: '480px',
      data: {
        title: 'Abort In-Progress Report',
        message: 'Stop this in-progress report? Queued acquisition and normalization work for this report will be dropped. Other reports and census jobs for the facility are not affected. The report will be soft-deleted. Reports deleted mid flight cannot be restored.',
        icon: 'cancel',
        iconColor: 'warn',
        confirmButtonText: 'Abort report'
      }
    });

    dialogRef.afterClosed().pipe(take(1)).subscribe(confirmed => {
      if (!confirmed) return;

      const progressSnackBar = this.snackBar.open('Aborting report, please wait...', 'Close');

      this.aggregationService.abortReport(reportScheduleId).subscribe({
        next: () => {
          progressSnackBar.dismiss();
          this.snackBar.open('Report aborted. In-flight work for this report will stop.', 'Close', { duration: 3000, panelClass: 'success-snackbar' });
          this.paginationMetadata.pageNumber = 0;
          this.loadReportSchedules();
        },
        error: (err) => {
          progressSnackBar.dismiss();
          const detail = this.extractDetail(err);
          this.dialog.open(AlertDialogComponent, {
            width: '420px',
            data: {
              title: 'Abort Failed',
              message: detail || 'Failed to abort the report. Please try again.',
              icon: 'error',
              iconColor: 'warn'
            }
          });
        }
      });
    });
  }

  onSoftDeleteReport(reportScheduleId: string): void {
    // Whatever can be cleaned up can be restored: only an aborted report stays deleted.
    const dialogRef = this.dialog.open(DeleteConfirmationDialogComponent, {
      width: '400px',
      data: {
        title: 'Clean Up Report',
        message: 'Remove this report and its associated acquisition logs? It can be restored later.',
        confirmButtonText: 'Clean up'
      }
    });

    dialogRef.afterClosed().pipe(take(1)).subscribe(confirmed => {
      if (!confirmed) return;

      const progressSnackBar = this.snackBar.open('Soft deleting report, please wait...', 'Close');

      this.aggregationService.softDeleteReport(reportScheduleId).subscribe({
        next: () => {
          progressSnackBar.dismiss();
          this.snackBar.open('Report soft deleted successfully', 'Close', { duration: 3000, panelClass: 'success-snackbar' });
          this.paginationMetadata.pageNumber = 0;
          this.loadReportSchedules();
        },
        error: (err) => {
          progressSnackBar.dismiss();
          const detail = this.extractDetail(err);
          const is409 = err.status === 409;
          this.dialog.open(AlertDialogComponent, {
            width: '420px',
            data: {
              title: is409 ? 'Report In Progress' : 'Soft Delete Failed',
              message: detail || (is409
                ? 'This report cannot be deleted because it is currently in progress. Please wait for it to complete.'
                : 'Failed to soft delete the report. Please try again.'),
              icon: is409 ? 'running_with_errors' : 'error',
              iconColor: 'warn'
            }
          });
        }
      });
    });
  }

  onRestoreReport(reportScheduleId: string): void {
    const dialogRef = this.dialog.open(DeleteConfirmationDialogComponent, {
      width: '400px',
      data: {
        title: 'Restore Report',
        message: 'Are you sure you want to restore this report and all its associated acquisition logs?',
        icon: 'restore',
        iconColor: 'primary',
        confirmButtonText: 'Restore'
      }
    });

    dialogRef.afterClosed().pipe(take(1)).subscribe(confirmed => {
      if (!confirmed) return;

      const progressSnackBar = this.snackBar.open('Restoring report, please wait...', 'Close');

      this.aggregationService.restoreReport(reportScheduleId).subscribe({
        next: () => {
          progressSnackBar.dismiss();
          this.snackBar.open('Report restored successfully', 'Close', { duration: 3000, panelClass: 'success-snackbar' });
          this.paginationMetadata.pageNumber = 0;
          this.loadReportSchedules();
        },
        error: (err) => {
          progressSnackBar.dismiss();
          const detail = this.extractDetail(err);
          this.dialog.open(AlertDialogComponent, {
            width: '420px',
            data: {
              title: 'Restore Failed',
              message: detail || 'Failed to restore the report. Please try again.',
              icon: 'error',
              iconColor: 'warn'
            }
          });
        }
      });
    });
  }

  protected extractDetail(err: any): string | null {
    if (!err.error) return null;
    if (typeof err.error === 'object') return err.error.detail ?? null;
    try { return JSON.parse(err.error)?.detail ?? null; } catch { return null; }
  }
}
