import {Component, OnDestroy, OnInit} from '@angular/core';

import {ActivatedRoute, RouterLink, RouterLinkActive} from '@angular/router';
import {CommonModule} from '@angular/common';
import {FacilityViewService} from '../../tenant/facility-view/facility-view.service';
import {
  IReportListSummary,
  ICategoryIssue,
  IValidationIssueCategoryMetadata
} from '../../tenant/facility-view/report-view.interface';
import {
  SubPreQualReportIssuesTableComponent
} from '../sub-pre-qual-report-issues-table/sub-pre-qual-report-issues-table.component';
import {SubPreQualReportMetaComponent} from '../sub-pre-qual-report-meta/sub-pre-qual-report-meta.component';
import {catchError, combineLatestWith, forkJoin, map, of, ReplaySubject, share, Subject, Subscription, switchMap, startWith, tap, throwError} from 'rxjs';
import {PageEvent} from '@angular/material/paginator';
import {UNCATEGORIZED_GUIDANCE} from '../validation-category.constants';
import {MatTabsModule} from '@angular/material/tabs';
import {MatIconModule} from '@angular/material/icon';
import {MatProgressSpinnerModule} from '@angular/material/progress-spinner';
import {isClinicalDataUnavailable, retentionStatusMessage} from '../../../interfaces/report/retention-status';

@Component({
  selector: 'app-sub-pre-qual-report-issues',
  imports: [
    CommonModule,
    SubPreQualReportMetaComponent,
    SubPreQualReportIssuesTableComponent,
    MatTabsModule,
    RouterLink,
    RouterLinkActive,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './sub-pre-qual-report-issues.component.html',
  styleUrls: ['./sub-pre-qual-report-issues.component.scss'],
  standalone: true
})
export class SubPreQualReportIssuesComponent implements OnInit, OnDestroy {
  private subscription: Subscription | undefined;
  facilityId: string = '';
  submissionId: string = '';
  categoryId: string = '';
  issueCount: number | undefined;
  countsUnavailable = false;
  inProgress = false;

  category: IValidationIssueCategoryMetadata | undefined;
  reportIssues: ICategoryIssue[] = [];
  availableCount = 0;
  pageIndex = 0;
  pageSize = 25;
  loadError: string | undefined;
  private readonly pageChanges = new Subject<PageEvent>();
  reportSummary: IReportListSummary | undefined;
  isLoading: boolean = true;

  constructor(
    private route: ActivatedRoute,
    private facilityViewService: FacilityViewService
  ) { }

  ngOnInit() {
    this.subscription = this.route.params.pipe(
      tap({
        next: params => {
          this.facilityId = params['facilityId'];
          this.submissionId = params['submissionId'];
          this.categoryId = params['categoryId'];
          this.category = undefined;
          this.issueCount = undefined;
          this.countsUnavailable = false;
          this.inProgress = false;
          this.reportSummary = undefined;
          this.reportIssues = [];
          this.availableCount = 0;
          // Findings are not asked for until the report has been read, so the page request no longer marks
          // the load as started. Without this, moving to another category showed "no saved issues" meanwhile.
          this.isLoading = true;
          this.loadError = undefined;
        }
      }),
      switchMap(() => {
        // One lookup of the report, shared by the page's details and by the decision to ask for findings.
        // A failure is kept rather than retried, so both readers see the same answer.
        const report = this.facilityViewService.getReportSummary(this.facilityId, this.submissionId, true).pipe(
          share({connector: () => new ReplaySubject<IReportListSummary>(1), resetOnError: false, resetOnComplete: false})
        );
        const metadata = forkJoin({
          report,
          counts: this.facilityViewService.getReportCategoryCounts(this.submissionId).pipe(
            catchError(error => error.status === 404 ? of(null) : throwError(() => error))
          )
        }).pipe(catchError(() => of(null)));
        const pages = this.pageChanges.pipe(
          startWith({pageIndex: 0, pageSize: 25} as PageEvent),
          tap({
            next: page => {
              this.pageIndex = page.pageIndex;
              this.pageSize = page.pageSize;
              this.isLoading = true;
              this.loadError = undefined;
            }
          }),
          switchMap(page => this.facilityViewService.getCategoryIssuesPage(
            this.facilityId, this.submissionId, this.categoryId, page.pageIndex + 1, page.pageSize
          ).pipe(catchError(() => of(null))))
        );
        // Validation refuses the findings of a report whose clinical data is going or gone, so they are
        // not asked for. A report that could not be read is handled as before: the findings are requested.
        const issues = report.pipe(
          catchError(() => of(undefined)),
          switchMap(summary => isClinicalDataUnavailable(summary?.retentionStatus) ? of(null) : pages)
        );
        // Metadata stays subscribed once per route while only findings change with each page.
        return metadata.pipe(
          combineLatestWith(issues),
          map(([metadata, issues]) => ({metadata, issues}))
        );
      })
    ).subscribe({
      next: response => {
        this.isLoading = false;
        if (!response.metadata) {
          this.loadError = 'Unable to load validation issues for this category.';
          return;
        }
        this.reportSummary = response.metadata.report;
        this.countsUnavailable = response.metadata.counts === null;
        this.inProgress = response.metadata.counts?.inProgress ?? false;
        const stored = response.metadata.counts?.categories.find(category =>
          category.categoryId.toLowerCase() === this.categoryId.toLowerCase());
        this.issueCount = this.countsUnavailable ? undefined : stored?.issues ?? 0;
        this.category = {
          id: this.categoryId,
          title: stored?.title ?? this.categoryId,
          acceptable: stored?.acceptable ?? null,
          guidance: this.categoryId.toLowerCase() === 'uncategorized' ? UNCATEGORIZED_GUIDANCE : stored?.guidance ?? '',
          severity: stored?.severity ?? ''
        };
        if (this.retentionMessage) {
          // The findings were not asked for, so there is nothing to list and nothing has failed.
          this.loadError = undefined;
          this.reportIssues = [];
          this.availableCount = 0;
          return;
        }
        if (!response.issues) {
          this.loadError = 'Unable to load validation issues for this category.';
          return;
        }
        this.reportIssues = response.issues.records;
        this.availableCount = response.issues.metadata.totalCount;
      }
    });
  }

  /** What happened to the report's clinical data, or an empty string when nothing has. */
  get retentionMessage(): string {
    return retentionStatusMessage(this.reportSummary?.retentionStatus);
  }

  changePage(page: PageEvent): void {
    this.pageChanges.next(page);
  }

  ngOnDestroy(): void {
    if (this.subscription) {
      this.subscription.unsubscribe();
    }
  }
}
