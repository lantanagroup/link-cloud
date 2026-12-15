import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { ChangeDetectorRef, Component, HostListener, OnDestroy, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';

import {
  IRubricSummary,
  IRubricVersionSummary,
  RubricDimension,
  RubricVersionStatus
} from '../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService } from '../../../services/gateway/validation/rubric.service';
import { dimensionLabel, statusLabel } from '../rubric-display';
import { EDITOR_DEFINITION_STATE, EDITOR_NOTICE_STATE } from '../rubric-editor/rubric-editor-state';

export const DIMENSIONS: RubricDimension[] = ['CONFORMANCE', 'TERMINOLOGY', 'COMPLETENESS', 'PLAUSIBILITY', 'CURRENCY'];
export const STATUSES: RubricVersionStatus[] = ['DRAFT', 'PUBLISHED', 'RETIRED'];
// shortcut: one request for every rubric, then filter/sort/page here (the API filters one status and no dimension); move to server paging if rubrics pass this
export const LOAD_LIMIT = 2000;

type SortKey = 'title' | 'updated';

/** When a version last changed: the newest of its lifecycle stamps. */
export function versionUpdated(v: IRubricVersionSummary): string | undefined {
  return [v.retiredAt, v.publishedAt, v.createdAt].filter(Boolean).sort().pop();
}

/** "Retired · was draft" when it was retired without ever being published. */
export function statusText(v: IRubricVersionSummary): string {
  return v.status === 'RETIRED' ? `Retired · was ${v.publishedAt ? 'published' : 'draft'}` : statusLabel(v.status);
}

/** Rubrics kept by search, status filter (any selected status) and dimension filter (latest version scores any selected). */
export function filterRubrics(all: IRubricSummary[], search: string, statuses: RubricVersionStatus[],
                              dims: RubricDimension[]): IRubricSummary[] {
  const q = search.trim().toLowerCase();
  return all.filter(r => {
    const versions = r.versions ?? [];
    const text = `${r.title ?? ''} ${r.rubricId} ${r.owner ?? ''} ${versions.map(v => v.semver).join(' ')}`.toLowerCase();
    return (!q || text.includes(q))
      && (!statuses.length || versions.some(v => statuses.includes(v.status)))
      && (!dims.length || dims.some(d => versions[0]?.dimensions?.includes(d)));
  });
}

/**
 * The rubric list from the V2 mockup: search, column filters, sorting, expandable versions and paging.
 * Opening, creating and duplicating reuse the existing rubric screens.
 */
@Component({
  selector: 'app-rubric-list-v2',
  imports: [DatePipe, FormsModule, NgTemplateOutlet, RouterLink],
  templateUrl: './rubric-list-v2.component.html',
  styleUrls: ['./rubric-list-v2.component.scss']
})
export class RubricListV2Component implements OnInit, OnDestroy {
  readonly dimensions = DIMENSIONS;
  readonly statuses = STATUSES;
  readonly pageSizes = [10, 25, 50];
  readonly dimensionLabel = dimensionLabel;
  readonly statusLabel = statusLabel;
  readonly statusText = statusText;
  readonly versionUpdated = versionUpdated;

  all: IRubricSummary[] = [];
  loading = true;
  error: string | null = null;

  search = '';
  searchOpen = false;
  statusFilter: RubricVersionStatus[] = [];
  dimFilter: RubricDimension[] = [];
  /** Null is the default order: most recently updated first. */
  sort: { key: SortKey; dir: 'asc' | 'desc' } | null = null;
  page = 1;
  pageSize = 10;

  /** Which header filter menu is open. */
  openMenu: 'dims' | 'status' | null = null;
  /** Which "+N" dimension popover is open: rubricId, or rubricId@semver for a version row. */
  dimsPopover: string | null = null;
  /** Rows the user expanded or collapsed by hand; the rest follow the status filter. */
  expanded: Record<string, boolean> = {};
  duplicating: string | null = null;

  private request?: Subscription;

  constructor(private rubricService: RubricService, private router: Router, private changeDetector: ChangeDetectorRef) {
  }

  ngOnInit(): void {
    this.load();
  }

  ngOnDestroy(): void {
    this.request?.unsubscribe();
  }

  load(): void {
    this.request?.unsubscribe();
    this.loading = true;
    this.error = null;
    this.request = this.rubricService.listRubrics({ allVersions: true, page: 0, size: LOAD_LIMIT, sortBy: 'updatedAt', sortDirection: 'desc' })
      .subscribe({
        next: page => {
          this.all = page.content;
          this.loading = false;
          this.changeDetector.markForCheck();
        },
        error: (error: RubricApiError) => {
          this.all = [];
          this.error = error.message;
          this.loading = false;
          this.changeDetector.markForCheck();
        }
      });
  }

  get filtered(): IRubricSummary[] {
    const rows = filterRubrics(this.all, this.search, this.statusFilter, this.dimFilter);
    const s = this.sort ?? { key: 'updated' as SortKey, dir: 'desc' as const };
    const val = (r: IRubricSummary) => s.key === 'updated'
      ? r.updatedAt ?? ''
      : (r.title || r.rubricId).toLowerCase();
    return rows.sort((a, b) => (s.dir === 'asc' ? 1 : -1) * val(a).localeCompare(val(b)));
  }

  get pages(): number {
    return Math.max(1, Math.ceil(this.filtered.length / this.pageSize));
  }

  get pageNumbers(): number[] {
    return Array.from({ length: this.pages }, (_, i) => i + 1);
  }

  get pageRows(): IRubricSummary[] {
    const page = Math.min(this.page, this.pages);
    return this.filtered.slice((page - 1) * this.pageSize, page * this.pageSize);
  }

  get rangeText(): string {
    const total = this.filtered.length;
    if (!total) {
      return '0 rubrics';
    }
    const page = Math.min(this.page, this.pages);
    return `${(page - 1) * this.pageSize + 1}–${Math.min(page * this.pageSize, total)} of ${total} rubric${total === 1 ? '' : 's'}`;
  }

  latest(r: IRubricSummary): IRubricVersionSummary | undefined {
    return r.versions?.[0];
  }

  /** The version the row's main action opens: the draft when there is one, otherwise the newest. */
  primary(r: IRubricSummary): IRubricVersionSummary | undefined {
    return r.versions?.find(v => v.status === 'DRAFT') ?? this.latest(r);
  }

  isOpen(r: IRubricSummary): boolean {
    return r.rubricId in this.expanded
      ? this.expanded[r.rubricId]
      : this.statusFilter.length > 0 && (r.versions?.length ?? 0) > 1;
  }

  toggle(r: IRubricSummary): void {
    this.expanded[r.rubricId] = !this.isOpen(r);
  }

  shownVersions(r: IRubricSummary): IRubricVersionSummary[] {
    return (r.versions ?? []).filter(v => !this.statusFilter.length || this.statusFilter.includes(v.status));
  }

  versionLink(r: IRubricSummary, v: IRubricVersionSummary): string[] {
    return v.status === 'DRAFT'
      ? ['/rubrics', r.rubricId, 'versions', v.semver, 'edit']
      : ['/rubrics', r.rubricId, 'versions', v.semver];
  }

  dimCount(d: RubricDimension): number {
    return this.all.filter(r => this.latest(r)?.dimensions?.includes(d)).length;
  }

  statusCount(s: RubricVersionStatus): number {
    return this.all.filter(r => r.versions?.some(v => v.status === s)).length;
  }

  toggleFilter<T>(list: T[], value: T, on: boolean): T[] {
    this.resetPage();
    return on ? [...list, value] : list.filter(x => x !== value);
  }

  setDims(list: RubricDimension[]): void {
    this.dimFilter = list;
    this.resetPage();
  }

  setStatuses(list: RubricVersionStatus[]): void {
    this.statusFilter = list;
    this.resetPage();
  }

  get anyFilter(): boolean {
    return !!(this.search || this.statusFilter.length || this.dimFilter.length);
  }

  clearAll(): void {
    this.search = '';
    this.searchOpen = false;
    this.statusFilter = [];
    this.dimFilter = [];
    this.resetPage();
  }

  closeSearch(): void {
    this.search = '';
    this.searchOpen = false;
    this.resetPage();
  }

  /** 1st click ascending, 2nd descending, 3rd back to the default order. */
  sortBy(key: SortKey): void {
    const s = this.sort;
    this.sort = !s || s.key !== key ? { key, dir: 'asc' } : s.dir === 'asc' ? { key, dir: 'desc' } : null;
    this.resetPage();
  }

  sortState(key: SortKey): 'ascending' | 'descending' | null {
    return this.sort?.key === key ? (this.sort.dir === 'asc' ? 'ascending' : 'descending') : null;
  }

  goTo(page: number): void {
    this.page = Math.min(Math.max(page, 1), this.pages);
  }

  resetPage(): void {
    this.page = 1;
  }

  @HostListener('document:keydown.escape')
  closePopups(): void {
    this.openMenu = null;
    this.dimsPopover = null;
  }

  /** Opens the copy in the new-rubric editor, unsaved, under a free id. */
  duplicate(r: IRubricSummary, v: IRubricVersionSummary | undefined): void {
    if (!v || this.duplicating) {
      return;
    }
    this.duplicating = `${r.rubricId}@${v.semver}`;
    this.rubricService.getVersion(r.rubricId, v.semver).subscribe({
      next: version => {
        this.duplicating = null;
        if (!version.definition) {
          this.error = 'This version\'s definition could not be read.';
          return;
        }
        let id = `${r.rubricId}-copy`;
        for (let n = 2; this.all.some(x => x.rubricId === id); n++) {
          id = `${r.rubricId}-copy-${n}`;
        }
        const definition = { ...version.definition, id, semver: '1.0.0' };
        const state = {
          [EDITOR_DEFINITION_STATE]: definition,
          [EDITOR_NOTICE_STATE]: `Copy of ${r.rubricId} v${v.semver}. Check the id, then save.`
        };
        void this.router.navigate(['/rubrics', '-', 'new'], { state });
      },
      error: (error: RubricApiError) => {
        this.duplicating = null;
        this.error = error.message;
        this.changeDetector.markForCheck();
      }
    });
  }
}
