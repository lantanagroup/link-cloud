import {Component, OnDestroy, OnInit, ViewChild} from '@angular/core';
import {ActivatedRoute, Router, RouterLink} from '@angular/router';
import {MatToolbarModule} from '@angular/material/toolbar';
import {MatIconModule} from '@angular/material/icon';
import {MatButtonModule} from '@angular/material/button';
import {MatDialogModule} from '@angular/material/dialog';
import {MatSnackBarModule} from '@angular/material/snack-bar';
import {MatTableModule} from '@angular/material/table';
import {MatPaginator, MatPaginatorModule} from '@angular/material/paginator';
import {MatSortModule} from '@angular/material/sort';
import {MatTooltipModule} from '@angular/material/tooltip';
import {BehaviorSubject, combineLatest, Observable, of} from 'rxjs';
import {debounceTime, distinctUntilChanged, map, startWith, switchMap, tap} from 'rxjs/operators';
import {CommonModule} from '@angular/common';
import {FontAwesomeModule} from '@fortawesome/angular-fontawesome';
import {FormControl, FormsModule, ReactiveFormsModule} from "@angular/forms";
import {MatCheckbox} from "@angular/material/checkbox";
import {MatFormFieldModule} from '@angular/material/form-field';
import {MatInputModule} from '@angular/material/input';
import {MatSelectModule} from '@angular/material/select';
import {MatDatepickerModule} from '@angular/material/datepicker';
import {MatAutocompleteModule} from '@angular/material/autocomplete';
import {ReportScheduleGridBase} from '../report-schedule-grid.base';
import {CriticalReportingIssuesComponent} from '../critical-reporting-issues/critical-reporting-issues.component';

@Component({
  selector: 'app-reports-dashboard',
  standalone: true,
  imports: [
    CommonModule,
    MatToolbarModule,
    MatIconModule,
    MatButtonModule,
    MatPaginatorModule,
    MatTableModule,
    MatSortModule,
    MatTooltipModule,
    RouterLink,
    FontAwesomeModule,
    FormsModule,
    ReactiveFormsModule,
    MatCheckbox,
    MatSnackBarModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatDatepickerModule,
    MatAutocompleteModule,
    CriticalReportingIssuesComponent
  ],
  templateUrl: './reports-dashboard.component.html',
  styleUrls: ['./reports-dashboard.component.scss']
})
export class ReportsDashboardComponent extends ReportScheduleGridBase implements OnInit, OnDestroy {
  @ViewChild(MatPaginator, { static: false }) paginator!: MatPaginator;

  // Facility is a filter here rather than fixed, so the dashboard owns the autocomplete.
  facilityInputControl = new FormControl<string>('');
  selectedFacilityId: string | null = null;
  filteredFacilities: Observable<{ facilityId: string; facilityName: string }[]> = of([]);
  private showDeletedSubject = new BehaviorSubject<boolean>(false);

  /** Show only stuck reports. Set from the dashboard warning's link (?stuck=true) or the checkbox. */
  stuckOnly = false;

  protected override pageSizeStorageKey = 'reportsDashboardPageSize';

  protected get facilityFilter(): string | undefined {
    return this.selectedFacilityId || this.facilityInputControl.value || undefined;
  }

  protected override get stuckFilter(): boolean {
    return this.stuckOnly;
  }

  constructor(
    private route: ActivatedRoute,
    private router: Router) {
    super();
  }

  ngOnInit(): void {
    this.initPagination();
    this.stuckOnly = this.route.snapshot.queryParamMap.get('stuck') === 'true';

    this.filteredFacilities = combineLatest([
      this.facilityInputControl.valueChanges.pipe(
        startWith(''),
        debounceTime(300),
        distinctUntilChanged(),
        // Clear the selected ID whenever the user edits the text. emitEvent:false
        // (used in onFacilitySelected) bypasses valueChanges, so the tap only
        // fires on real keystrokes, not on programmatic selection.
        tap(() => { this.selectedFacilityId = null; })
      ),
      this.showDeletedSubject
    ]).pipe(
      switchMap(([term, includeDeleted]) => {
        const search = typeof term === 'string' ? term : '';
        return this.tenantService.autocompleteFacilities(search, includeDeleted);
      }),
      map(results => Object.entries(results || {}).map(([facilityId, facilityName]) => ({ facilityId, facilityName: facilityName as string })))
    );

    this.watchReportIdFilter();
    this.loadReportSchedules();

    // Angular keeps this component when only the query string changes, for example when "Reports" in the
    // nav bar is clicked while ?stuck=true is showing. The first value and the one the checkbox writes
    // back both equal stuckOnly, so neither loads the list a second time.
    this.subscription = this.route.queryParamMap.subscribe(params => {
      const stuck = params.get('stuck') === 'true';
      if (stuck !== this.stuckOnly) {
        this.stuckOnly = stuck;
        this.clearShowDeletedWhileStuck();
        this.leaveStuckSinceSortWhenHidden();
        this.applyFilters();
      }
    });
  }

  override clearFilters(): void {
    this.facilityInputControl.setValue('', { emitEvent: false });
    this.selectedFacilityId = null;
    this.stuckOnly = false;
    this.leaveStuckSinceSortWhenHidden();
    this.syncStuckQueryParam();
    super.clearFilters();
  }

  override hasActiveFilters(): boolean {
    return this.stuckOnly || !!(this.selectedFacilityId || this.facilityInputControl.value) || super.hasActiveFilters();
  }

  /** The stuck date is only meaningful while the list is limited to stuck reports. */
  override getColumns(): string[] {
    const cols = super.getColumns();
    if (this.stuckOnly) {
      cols.splice(cols.indexOf('status') + 1, 0, 'stuckSince');
    }
    return cols;
  }

  onStuckOnlyChange(): void {
    this.clearShowDeletedWhileStuck();
    this.leaveStuckSinceSortWhenHidden();
    this.syncStuckQueryParam();
    this.applyFilters();
  }

  // A deleted report is never stuck, so "Show deleted" has nothing to add while "Stuck only" is on: it
  // is cleared here and disabled in the template. The facility autocomplete follows the deleted toggle,
  // so it is told too. The caller reloads the list.
  private clearShowDeletedWhileStuck(): void {
    if (this.stuckOnly && this.showDeleted) {
      this.showDeleted = false;
      this.showDeletedSubject.next(false);
    }
  }

  // The Stuck Since column goes away with the filter. A list left sorted by it would be ordered by a date
  // nobody can see, so it returns to the default order. The caller reloads the list.
  private leaveStuckSinceSortWhenHidden(): void {
    if (!this.stuckOnly && this.currentSortBy === 'StuckSince') {
      this.resetSort();
    }
  }

  // Keeps the address in step with the checkbox, so a reload or a copied link shows the same list.
  private syncStuckQueryParam(): void {
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { stuck: this.stuckOnly ? 'true' : null },
      queryParamsHandling: 'merge',
      replaceUrl: true
    });
  }

  // The autocomplete list respects the deleted toggle, so it has to be told about it too.
  override onShowDeletedChange(): void {
    this.showDeletedSubject.next(this.showDeleted);
    super.onShowDeletedChange();
  }

  onFacilitySelected(fac: { facilityId: string; facilityName: string }): void {
    this.selectedFacilityId = fac.facilityId;
    this.facilityInputControl.setValue(fac.facilityName || fac.facilityId, { emitEvent: false });
    this.applyFilters();
  }

  clearFacilityFilter(): void {
    this.selectedFacilityId = null;
    this.facilityInputControl.setValue('', { emitEvent: false });
    this.applyFilters();
  }

  displayFacility(fac: { facilityId: string; facilityName: string } | string | null): string {
    if (!fac) return '';
    if (typeof fac === 'string') return fac;
    return fac.facilityName || fac.facilityId;
  }

  navigateTo(path: string): void {
    this.router.navigate([path]);
  }
}
