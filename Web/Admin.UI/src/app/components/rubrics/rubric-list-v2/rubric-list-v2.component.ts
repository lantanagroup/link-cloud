import { DOCUMENT, DatePipe, NgTemplateOutlet } from '@angular/common';
import { ChangeDetectorRef, Component, HostListener, OnDestroy, OnInit, ViewEncapsulation, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatDialog } from '@angular/material/dialog';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';

import {
  IRubricListQuery,
  IRubricSummary,
  IRubricVersionSummary,
  RubricDimension,
  RubricVersionStatus
} from '../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService } from '../../../services/gateway/validation/rubric.service';
import { ActionMenuComponent } from '../../core/action-menu/action-menu.component';
import { ColumnPickerComponent, PickerColumn } from '../../core/column-picker/column-picker.component';
import { FilterMenuComponent, FilterOption } from '../../core/filter-menu/filter-menu.component';
import { KpiCardComponent } from '../../core/kpi-card/kpi-card.component';
import { SearchPopoverComponent } from '../../core/search-popover/search-popover.component';
import { NewRubricPanelComponent } from '../new-rubric-panel/new-rubric-panel.component';
import { RubricHistoryDialogComponent, RubricHistoryDialogData } from '../rubric-history-dialog/rubric-history-dialog.component';
import { dimensionLabel, statusLabel } from '../rubric-display';
import { openInEditor } from '../rubric-editor/rubric-editor-state';

export const DIMENSIONS: RubricDimension[] = ['CONFORMANCE', 'TERMINOLOGY', 'COMPLETENESS', 'PLAUSIBILITY', 'CURRENCY'];
export const STATUSES: RubricVersionStatus[] = ['DRAFT', 'PUBLISHED', 'RETIRED'];
/** How long typing in the search waits before asking the API. */
const SEARCH_DELAY_MS = 300;

// shortcut: fixed numbers until the API returns rubric counts; replace with that response when it exists
export const RUBRIC_KPIS = [
  { label: 'All versions', value: 24, accent: '#8fb0d6' },
  { label: 'Draft', value: 6, accent: '#f4a37c' },
  { label: 'Published', value: 14, accent: '#9cc56b' },
  { label: 'Retired', value: 4, accent: '#c9ccd8' }
];

export type ListColumnKey = 'dimensions' | 'updated' | 'status' | 'owner' | 'created';

/** The columns that can be shown, each with the width in px it is comfortable at. */
export const LIST_COLUMNS: (PickerColumn & { key: ListColumnKey; width: number })[] = [
  { key: 'dimensions', label: 'Dimensions', width: 260 },
  { key: 'updated', label: 'Updated on', width: 150 },
  { key: 'status', label: 'Status', width: 170 },
  { key: 'owner', label: 'Owner', width: 210 },
  { key: 'created', label: 'Created on', width: 150 }
];
export const DEFAULT_LIST_COLUMNS: ListColumnKey[] = ['dimensions', 'updated', 'status'];
const RUBRIC_COLUMN_WIDTH = 380;
const ACTIONS_COLUMN_WIDTH = 160;

type SortKey = 'title' | 'updated' | 'owner' | 'created';
/** The rubric field the API sorts on for each sortable column. */
const SORT_FIELDS: Record<SortKey, string> = { title: 'title', updated: 'updatedAt', owner: 'owner', created: 'createdAt' };

/** The API request for one page: search, a single status and the sort go to the API. */
export function listQuery(page: number, size: number, search: string, statuses: RubricVersionStatus[],
                          sort: { key: SortKey; dir: 'asc' | 'desc' } | null): IRubricListQuery {
  const { key, dir } = sort ?? { key: 'updated' as SortKey, dir: 'desc' as const };
  return {
    page: page - 1,
    size,
    search: search.trim() || undefined,
    // The API filters on one status; with more selected they are applied to the page in pageFilter.
    status: statuses.length === 1 ? statuses[0] : undefined,
    allVersions: true,
    sortBy: SORT_FIELDS[key],
    sortDirection: dir
  };
}

/**
 * What the API cannot filter, applied to the rubrics of the page: two or more statuses (any of them), and
 * dimensions (the latest version scores any selected).
 */
export function pageFilter(rubrics: IRubricSummary[], statuses: RubricVersionStatus[], dimensions: RubricDimension[]): IRubricSummary[] {
  return rubrics.filter(rubric => {
    const versions = rubric.versions ?? [];
    return (statuses.length < 2 || versions.some(version => statuses.includes(version.status)))
      && (!dimensions.length || dimensions.some(d => versions[0]?.dimensions?.includes(d)));
  });
}

/** When a version last changed: the newest of its lifecycle stamps. */
export function versionUpdated(version: IRubricVersionSummary): string | undefined {
  return [version.retiredAt, version.publishedAt, version.createdAt].filter(Boolean).sort().pop();
}

/** "Retired · was draft" when it was retired without ever being published. */
export function statusText(version: IRubricVersionSummary): string {
  return version.status === 'RETIRED' ? `Retired · was ${version.publishedAt ? 'published' : 'draft'}` : statusLabel(version.status);
}

/** The mockup's fonts. Loaded by this page, not index.html, so no other page of the application changes. */
export const RUBRIC_V2_FONTS = 'https://fonts.googleapis.com/css2?family=Figtree:wght@400;500;600;700;800&family=Montserrat:wght@600;700&display=swap';

/** Adds the stylesheet link once, however often the page is opened. */
export function loadFonts(doc: Document, href = RUBRIC_V2_FONTS): void {
  if (!doc.head.querySelector(`link[href="${href}"]`)) {
    doc.head.appendChild(Object.assign(doc.createElement('link'), { rel: 'stylesheet', href }));
  }
}

/**
 * The rubric list from the V2 mockup: KPI cards, search, column filters and choice, sorting, expandable
 * versions and paging. The API pages, searches and sorts; opening, creating and duplicating reuse the
 * existing rubric screens.
 */
@Component({
  selector: 'app-rubric-list-v2',
  imports: [
    ActionMenuComponent, ColumnPickerComponent, DatePipe, FilterMenuComponent, FormsModule, KpiCardComponent,
    NewRubricPanelComponent, NgTemplateOutlet, RouterLink, SearchPopoverComponent
  ],
  templateUrl: './rubric-list-v2.component.html',
  // Styled by styles/rubric-list.scss, loaded once for the application, so it is not held to the build's
  // limit on one component's stylesheet.
  encapsulation: ViewEncapsulation.None
})
export class RubricListV2Component implements OnInit, OnDestroy {
  readonly pageSizes = [10, 25, 50];
  readonly dimensionLabel = dimensionLabel;
  readonly dimensionOptions: FilterOption[] = DIMENSIONS.map(value => ({ value, label: dimensionLabel(value) }));
  readonly statusOptions: FilterOption[] = STATUSES.map(value => ({ value, label: statusLabel(value) }));
  readonly statusText = statusText;
  readonly versionUpdated = versionUpdated;
  readonly kpis = RUBRIC_KPIS;
  readonly listColumns = LIST_COLUMNS;
  readonly defaultColumns = DEFAULT_LIST_COLUMNS;

  /** The rubrics of the current page, as the API returned them. */
  rows: IRubricSummary[] = [];
  /** Rubrics matching the search and status across every page, as the API counts them. */
  total = 0;
  pages = 1;
  loading = true;
  error: string | null = null;

  search = '';
  statusFilter: RubricVersionStatus[] = [];
  dimensionFilter: RubricDimension[] = [];
  /** Keys of the optional columns shown, in order; kept only while the page is open. */
  shownColumns: string[] = [...DEFAULT_LIST_COLUMNS];
  newRubricOpen = false;
  /** Null is the default order: most recently updated first. */
  sort: { key: SortKey; dir: 'asc' | 'desc' } | null = null;
  page = 1;
  pageSize = 10;

  /** Which "+N" dimension popover is open: rubricId, or rubricId@semver for a version row. */
  dimensionPopover: string | null = null;
  /** Rows the user expanded or collapsed by hand; the rest follow the status filter. */
  expanded: Record<string, boolean> = {};
  duplicating: string | null = null;

  private request?: Subscription;
  private searchTimer?: ReturnType<typeof setTimeout>;

  constructor(private rubricService: RubricService, private router: Router, private changeDetector: ChangeDetectorRef,
              private dialog: MatDialog) {
    loadFonts(inject(DOCUMENT));
  }

  ngOnInit(): void {
    this.load();
  }

  ngOnDestroy(): void {
    this.request?.unsubscribe();
    clearTimeout(this.searchTimer);
  }

  /** Asks the API for the current page; a newer request replaces one still running. */
  load(): void {
    this.request?.unsubscribe();
    this.loading = true;
    this.error = null;
    this.request = this.rubricService.listRubrics(listQuery(this.page, this.pageSize, this.search, this.statusFilter, this.sort))
      .subscribe({
        next: page => {
          this.rows = page.content;
          this.total = page.totalElements;
          this.pages = Math.max(1, page.totalPages);
          this.loading = false;
          this.changeDetector.markForCheck();
        },
        error: (error: RubricApiError) => {
          this.rows = [];
          this.total = 0;
          this.pages = 1;
          this.error = error.message;
          this.loading = false;
          this.changeDetector.markForCheck();
        }
      });
  }

  /** The page's rubrics after the filters the API cannot apply. */
  get pageRows(): IRubricSummary[] {
    return pageFilter(this.rows, this.statusFilter, this.dimensionFilter);
  }

  get columns(): typeof LIST_COLUMNS {
    return this.shownColumns.map(key => LIST_COLUMNS.find(column => column.key === key)!).filter(Boolean);
  }

  /** Each column's share of the table, so the table keeps the widths it would have at its minimum. */
  get columnWidths(): { rubric: number; actions: number; columns: number[]; total: number } {
    const columns = this.columns.map(column => column.width);
    const total = RUBRIC_COLUMN_WIDTH + ACTIONS_COLUMN_WIDTH + columns.reduce((sum, width) => sum + width, 0);
    const share = (width: number) => width / total * 100;
    return { rubric: share(RUBRIC_COLUMN_WIDTH), actions: share(ACTIONS_COLUMN_WIDTH), columns: columns.map(share), total };
  }

  get pageNumbers(): number[] {
    return Array.from({ length: this.pages }, (_, i) => i + 1);
  }

  get rangeText(): string {
    if (!this.total) {
      return '0 rubrics';
    }
    const from = (this.page - 1) * this.pageSize + 1;
    return `${from}–${Math.min(this.page * this.pageSize, this.total)} of ${this.total} rubric${this.total === 1 ? '' : 's'}`;
  }

  latest(rubric: IRubricSummary): IRubricVersionSummary | undefined {
    return rubric.versions?.[0];
  }

  /** The version the row's main action opens: the draft when there is one, otherwise the newest. */
  primary(rubric: IRubricSummary): IRubricVersionSummary | undefined {
    return rubric.versions?.find(version => version.status === 'DRAFT') ?? this.latest(rubric);
  }

  isOpen(rubric: IRubricSummary): boolean {
    return rubric.rubricId in this.expanded
      ? this.expanded[rubric.rubricId]
      : this.statusFilter.length > 0 && (rubric.versions?.length ?? 0) > 1;
  }

  toggle(rubric: IRubricSummary): void {
    this.expanded[rubric.rubricId] = !this.isOpen(rubric);
  }

  shownVersions(rubric: IRubricSummary): IRubricVersionSummary[] {
    return (rubric.versions ?? []).filter(version => !this.statusFilter.length || this.statusFilter.includes(version.status));
  }

  versionLink(rubric: IRubricSummary, version: IRubricVersionSummary): string[] {
    return version.status === 'DRAFT'
      ? ['/rubrics', rubric.rubricId, 'versions', version.semver, 'edit']
      : ['/rubrics', rubric.rubricId, 'versions', version.semver];
  }

  setDimensionFilter(list: RubricDimension[]): void {
    // Applied to the page already loaded; the API has no dimension filter.
    this.dimensionFilter = list;
  }

  setStatusFilter(list: RubricVersionStatus[]): void {
    this.statusFilter = list;
    this.reload();
  }

  /** Waits for typing to pause before asking the API. */
  searchChanged(): void {
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.reload(), SEARCH_DELAY_MS);
  }

  clearAll(): void {
    this.search = '';
    this.statusFilter = [];
    this.dimensionFilter = [];
    this.reload();
  }

  clearSearch(): void {
    this.search = '';
    this.reload();
  }

  /** 1st click ascending, 2nd descending, 3rd back to the default order. */
  sortBy(key: SortKey): void {
    const s = this.sort;
    this.sort = !s || s.key !== key ? { key, dir: 'asc' } : s.dir === 'asc' ? { key, dir: 'desc' } : null;
    this.reload();
  }

  sortState(key: SortKey): 'ascending' | 'descending' | null {
    return this.sort?.key === key ? (this.sort.dir === 'asc' ? 'ascending' : 'descending') : null;
  }

  goTo(page: number): void {
    const target = Math.min(Math.max(page, 1), this.pages);
    if (target !== this.page) {
      this.page = target;
      this.load();
    }
  }

  /** Back to the first page, and asks again. */
  reload(): void {
    this.page = 1;
    this.load();
  }

  /** The rubric's history in a popup; on a version row, filtered to that version. */
  openHistory(rubric: IRubricSummary, semver?: string): void {
    this.dialog.open<RubricHistoryDialogComponent, RubricHistoryDialogData>(RubricHistoryDialogComponent, {
      data: { rubric, semver }, width: 'min(1080px, 96vw)', maxWidth: '96vw', autoFocus: 'dialog', ariaLabel: 'History of changes',
      panelClass: 'rubric-history-panel', backdropClass: 'rubric-history-backdrop'
    });
  }

  @HostListener('document:keydown.escape')
  closeDimensionPopover(): void {
    this.dimensionPopover = null;
  }

  /** Opens the copy in the new-rubric editor, unsaved, under a free id. */
  duplicate(rubric: IRubricSummary, version: IRubricVersionSummary | undefined): void {
    if (!version || this.duplicating) {
      return;
    }
    const { rubricId } = rubric, { semver } = version;
    this.duplicating = `${rubricId}@${semver}`;
    this.rubricService.getVersion(rubricId, semver).subscribe({
      next: detail => {
        this.duplicating = null;
        if (!detail.definition) {
          this.error = 'This version\'s definition could not be read.';
          return;
        }
        // shortcut: only the loaded page's ids are checked; a taken id is refused when the draft is saved
        let id = `${rubricId}-copy`;
        for (let n = 2; this.rows.some(other => other.rubricId === id); n++) {
          id = `${rubricId}-copy-${n}`;
        }
        void openInEditor(this.router, { ...detail.definition, id, semver: '1.0.0' },
          `Copy of ${rubricId} v${semver}. Check the id, then save.`, rubricId);
      },
      error: (error: RubricApiError) => {
        this.duplicating = null;
        this.error = error.message;
        this.changeDetector.markForCheck();
      }
    });
  }
}
