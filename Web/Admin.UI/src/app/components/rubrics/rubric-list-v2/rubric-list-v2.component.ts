import { DOCUMENT, DatePipe, NgTemplateOutlet, SlicePipe } from '@angular/common';
import { ChangeDetectorRef, Component, HostListener, OnDestroy, OnInit, ViewEncapsulation, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router, RouterLink } from '@angular/router';
import { catchError, firstValueFrom, of, Subscription, switchMap, timer } from 'rxjs';

import {
  IRubricSearchPage,
  IRubricSearchRequest,
  IRubricSearchResult,
  IRubricSearchVersion,
  IRubricListColumnSetting,
  IRubricSettings,
  RubricDimension,
  RubricVersionStatus
} from '../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService } from '../../../services/gateway/validation/rubric.service';
import { ActionsMenuComponent, MenuSection } from '../../core/actions-menu/actions-menu.component';
import { ColumnPickerComponent, PickerColumn } from '../../core/column-picker/column-picker.component';
import { FilterMenuComponent, FilterOption } from '../../core/filter-menu/filter-menu.component';
import { KpiCardComponent } from '../../core/kpi-card/kpi-card.component';
import { SearchPopoverComponent } from '../../core/search-popover/search-popover.component';
import { NewRubricPanelComponent } from '../new-rubric-panel/new-rubric-panel.component';
import { ServiceDownComponent } from '../rubric-v2-shared/service-down/service-down.component';
import { StatusBadgeComponent } from '../rubric-v2-shared/status-badge/status-badge.component';
import { openRubricHistory } from '../rubric-history-dialog/rubric-history-dialog.component';
import { statusLabel } from '../rubric-display';
import { dimensionName, SETTINGS_RETRY_MS } from '../rubric-v2-shared/settings-labels';
import { openInEditor } from '../rubric-editor/rubric-editor-state';
import { openNewVersion } from '../rubric-edit-v2/new-version-dialog/new-version-dialog.component';
import { nextVersion } from '../rubric-draft';
import { RUBRIC_V2_TEXT } from '../rubric-v2-shared/rubric-v2-text.constants';
import { showToast } from '../../core/toast/toast';
import { TooltipDirective } from '../../core/tooltip/tooltip.directive';

export const STATUSES: RubricVersionStatus[] = ['DRAFT', 'PUBLISHED', 'RETIRED'];
/** How long typing in the search waits before asking the API. */
const SEARCH_DELAY_MS = 300;

/** The KPI cards, from the search's version counts, which ignore every filter. */
export function rubricKpis(counts: IRubricSearchPage['statusCounts']): { label: string; value: number; accent: string }[] {
  const draft = counts.DRAFT ?? 0, published = counts.PUBLISHED ?? 0, retired = counts.RETIRED ?? 0;
  return [
    { label: RUBRIC_V2_TEXT.list.kpis.all, value: draft + published + retired, accent: '#8fb0d6' },
    { label: RUBRIC_V2_TEXT.list.kpis.draft, value: draft, accent: '#f4a37c' },
    { label: RUBRIC_V2_TEXT.list.kpis.published, value: published, accent: '#9cc56b' },
    { label: RUBRIC_V2_TEXT.list.kpis.retired, value: retired, accent: '#c9ccd8' }
  ];
}

/** What a row's ⋯ menu can do. */
export type RowAction = 'newVersion' | 'duplicate' | 'history' | 'compare';

/** A column the service lists in its settings (rubricListColumns), with the width in px it is comfortable at. */
export type ListColumn = PickerColumn & IRubricListColumnSetting & { width: number };

/** Layout only: the service says which columns exist, not how wide they are. Unlisted columns get the default. */
const COLUMN_WIDTHS: Record<string, number> = { dimensions: 260, status: 170, rubricOwner: 160 };
const DEFAULT_COLUMN_WIDTH = 150;
const RUBRIC_COLUMN_WIDTH = 320;
const ACTIONS_COLUMN_WIDTH = 190;

/** The columns always shown, in the service's order: the first leads each row (the rubric), the last ends it (its actions). */
export function fixedColumns(settings: IRubricSettings | null | undefined): IRubricListColumnSetting[] {
  return (settings?.rubricListColumns ?? []).filter(column => !column.isOptional);
}

/** The Owner filter's choice for versions without an owner. Sent as noOwner, never as an owner: owners are never blank. */
export const NO_OWNER = '';
const NO_OWNER_LABEL = RUBRIC_V2_TEXT.list.noOwner;

/** The columns the user may show or hide, in the service's order. */
export function listColumns(settings: IRubricSettings | null | undefined): ListColumn[] {
  return (settings?.rubricListColumns ?? []).filter(column => column.isOptional)
    .map(column => ({ ...column, key: column.name, width: COLUMN_WIDTHS[column.name] ?? DEFAULT_COLUMN_WIDTH }));
}

/** The columns shown when the page opens: those the service selects by default. */
export function defaultColumns(columns: ListColumn[]): string[] {
  return columns.filter(column => column.isDefaultSelected !== false).map(column => column.key);
}

/** A sortable column's name, which is also its sort field. */
type SortKey = string;

/** The search for one page: every filter, the paging and the sort go to the API. */
export function searchRequest(page: number, size: number, search: string, statuses: RubricVersionStatus[],
                              dimensions: RubricDimension[], owners: string[], sort: { key: SortKey; dir: 'asc' | 'desc' } | null): IRubricSearchRequest {
  const named = owners.filter(owner => owner !== NO_OWNER);
  return {
    page: page - 1,
    size,
    search: search.trim() || undefined,
    status: statuses.length ? statuses : undefined,
    dimension: dimensions.length ? dimensions : undefined,
    owner: named.length ? named : undefined,
    noOwner: owners.includes(NO_OWNER) || undefined,
    sort: sort ? `${sort.key},${sort.dir}` : undefined
  };
}

/** What the list remembers for the browser tab: search, filters, sort, paging, columns and expanded rows survive a refresh and a visit to a rubric. */
export interface ListState {
  search: string;
  statuses: RubricVersionStatus[];
  dimensions: RubricDimension[];
  owners: string[];
  sort: { key: SortKey; dir: 'asc' | 'desc' } | null;
  page: number;
  pageSize: number;
  /** Optional columns shown, in order; null until the user has a choice saved, so the service's defaults apply. */
  columns: string[] | null;
  expanded: Record<string, boolean>;
}

export const LIST_STATE_KEY = 'rubric-list-v2';

const strings = (value: unknown): string[] => Array.isArray(value) ? value.filter((item): item is string => typeof item === 'string') : [];

/** The saved state, or null when there is none. Storage is the user's to edit, so every field is checked and a bad one dropped. */
export function readListState(storage: Pick<Storage, 'getItem'>, pageSizes: number[]): Partial<ListState> | null {
  let saved: Record<string, unknown>;
  try {
    saved = JSON.parse(storage.getItem(LIST_STATE_KEY) ?? 'null');
  } catch {
    return null;
  }
  if (!saved || typeof saved !== 'object') {
    return null;
  }
  const sort = saved['sort'] as ListState['sort'];
  return {
    search: typeof saved['search'] === 'string' ? saved['search'] : '',
    statuses: strings(saved['statuses']).filter((s): s is RubricVersionStatus => STATUSES.includes(s as RubricVersionStatus)),
    dimensions: strings(saved['dimensions']) as RubricDimension[],
    owners: strings(saved['owners']),
    sort: sort && typeof sort.key === 'string' && (sort.dir === 'asc' || sort.dir === 'desc') ? { key: sort.key, dir: sort.dir } : null,
    page: Number.isInteger(saved['page']) && (saved['page'] as number) > 0 ? saved['page'] as number : 1,
    pageSize: pageSizes.includes(saved['pageSize'] as number) ? saved['pageSize'] as number : pageSizes[0],
    columns: Array.isArray(saved['columns']) ? strings(saved['columns']) : null,
    expanded: Object.fromEntries(Object.entries(saved['expanded'] && typeof saved['expanded'] === 'object' ? saved['expanded'] : {})
      .filter(([, open]) => typeof open === 'boolean')) as Record<string, boolean>
  };
}

/** The saved column choice first, keeping only columns the service still lists; the service's defaults when none was saved, or none survives. */
export function shownColumnsFrom(saved: string[] | null, columns: ListColumn[], defaults: string[]): string[] {
  if (saved === null) {
    return [...defaults];
  }
  const known = saved.filter(key => columns.some(column => column.key === key));
  return known.length || !saved.length ? known : [...defaults];
}

export function saveListState(storage: Pick<Storage, 'setItem'>, state: ListState): void {
  try {
    storage.setItem(LIST_STATE_KEY, JSON.stringify(state));
  } catch {
    // storage full or blocked: the list still works, it just won't remember
  }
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
    ActionsMenuComponent, ColumnPickerComponent, DatePipe, FilterMenuComponent, FormsModule, KpiCardComponent,
    NewRubricPanelComponent, NgTemplateOutlet, RouterLink, SearchPopoverComponent, ServiceDownComponent, SlicePipe, StatusBadgeComponent,
    TooltipDirective
  ],
  templateUrl: './rubric-list-v2.component.html',
  // Styled by styles/rubric-list.scss, loaded once for the application, so it is not held to the build's
  // limit on one component's stylesheet.
  encapsulation: ViewEncapsulation.None
})
export class RubricListV2Component implements OnInit, OnDestroy {
  readonly pageSizes = [10, 25, 50];
  /** The service's settings, fetched once for every rubric page (RubricService caches them). */
  settings: IRubricSettings | null = null;
  /** The settings could not be read: the list says so, with Try again, as the editor does. */
  settingsFailed = false;
  /** Try again was used and the settings still could not be read. */
  settingsRetried = false;
  /** Why the settings could not be read, for the banner's details. */
  settingsReason: string | null = null;
  protected readonly text = RUBRIC_V2_TEXT.list;
  protected readonly alertText = RUBRIC_V2_TEXT.settingsAlert;
  protected readonly none = RUBRIC_V2_TEXT.none;
  protected readonly noDescription = RUBRIC_V2_TEXT.noDescription;
  /** An owner longer than this is cut, with the whole name in a tooltip, so it stays on one line. */
  protected readonly ownerLength = 10;
  listColumns: ListColumn[] = [];
  defaultColumns: string[] = [];
  /** The always-shown column that leads each row (the rubric) and the one that ends it (its actions), as the service lists them. */
  leadColumn: IRubricListColumnSetting | null = null;
  endColumn: IRubricListColumnSetting | null = null;
  /** The always-shown columns' labels, for the column picker. */
  fixedLabels: string[] = [this.text.rubricColumn, this.text.actionsColumn];
  dimensionOptions: FilterOption[] = [];
  readonly statusOptions: FilterOption[] = STATUSES.map(value => ({ value, label: statusLabel(value) }));

  kpis = rubricKpis({});
  /** The rubrics of the current page, each with only the versions matching every filter. */
  rows: IRubricSearchResult[] = [];
  /** Rubrics matching the search and filters across every page, as the API counts them. */
  total = 0;
  pages = 1;
  loading = true;
  error: string | null = null;
  /** The list could not reach the Validation service: the page shows only the service-down message, with one Try again. */
  serviceDown = false;

  search = '';
  statusFilter: RubricVersionStatus[] = [];
  dimensionFilter: RubricDimension[] = [];
  ownerFilter: string[] = [];
  /** The owners the versions have, from the service, and No owner; none when they could not be read. */
  ownerOptions: FilterOption[] = [];
  /** Keys of the optional columns shown, in order; remembered for the browser tab. */
  shownColumns: string[] = [];
  /** The column choice read from storage, kept until the settings arrive to check it against. */
  private savedColumns: string[] | null = null;
  /**
   * Remembered filters, sort and page, held back until the settings load: without them their columns are hidden, so
   * the list would be filtered by something the user cannot see or clear. A key the user overrides meanwhile is dropped.
   */
  private held: Partial<Pick<ListState, 'statuses' | 'dimensions' | 'owners' | 'sort' | 'page'>> | null = null;
  newRubricOpen = false;
  /** Null is the default order: most recently updated first. */
  sort: { key: SortKey; dir: 'asc' | 'desc' } | null = null;
  page = 1;
  pageSize = 10;

  /** Which "+N" dimension popover is open: rubricId, or rubricId@semver for a version row. */
  dimensionPopover: string | null = null;
  /** Where it opens, fixed to the window so the table's scrolling box cannot cut it off. */
  popoverAt = { top: 0, left: 0 };
  /** Rows the user expanded or collapsed by hand since the search or a filter last changed; the rest follow the status filter. */
  expanded: Record<string, boolean> = {};
  duplicating: string | null = null;

  private request?: Subscription;
  private settingsRequest?: Subscription;
  private ownersRequest?: Subscription;
  private searchTimer?: ReturnType<typeof setTimeout>;
  /** Each row's ⋯ menu, built once for what it depends on, so change detection does not rebuild every menu. */
  private readonly rowMenus = new Map<string, MenuSection<RowAction>[]>();
  private readonly snackBar = inject(MatSnackBar);

  constructor(private rubricService: RubricService, private router: Router, private changeDetector: ChangeDetectorRef,
              private dialog: MatDialog) {
    loadFonts(inject(DOCUMENT));
  }

  ngOnInit(): void {
    // read first: the settings may arrive at once from RubricService's cache
    const saved = readListState(sessionStorage, this.pageSizes);
    if (saved) {
      Object.assign(this, {
        search: saved.search, pageSize: saved.pageSize, expanded: saved.expanded, savedColumns: saved.columns,
        held: { statuses: saved.statuses, dimensions: saved.dimensions, owners: saved.owners, sort: saved.sort, page: saved.page }
      });
    }
    this.readSettings();
    // the owner filter matches each version's own owner, so it offers the owners the versions have
    this.ownersRequest = this.rubricService.getVersionOwners().pipe(catchError(() => of(null))).subscribe(owners => {
      this.ownerOptions = owners
        ? [...owners.map(owner => ({ value: owner, label: owner })), { value: NO_OWNER, label: NO_OWNER_LABEL }]
        : [];
      this.changeDetector.markForCheck();
    });
    this.load();
  }

  /** Try again on the service-down message: the list, and the settings too when they failed. */
  retryAll(): void {
    if (this.settingsFailed) {
      this.retrySettings();
    }
    this.load();
  }

  /** Reads the settings again after they failed (RubricService keeps no failed answer). */
  retrySettings(): void {
    this.settingsFailed = false;
    this.readSettings(true);
  }

  /** Reads the settings; the first read asks once more, quietly, after a short wait before it counts as failed. */
  private readSettings(retried = false): void {
    this.settingsRequest?.unsubscribe();
    const read = () => this.rubricService.getSettings();
    this.settingsRequest = read().pipe(
      switchMap(settings => settings || retried ? of(settings) : timer(SETTINGS_RETRY_MS).pipe(switchMap(read)))
    ).subscribe(settings => {
      this.settings = settings;
      this.settingsFailed = !settings;
      this.settingsRetried = !settings && retried;
      this.settingsReason = settings ? null : this.rubricService.settingsError;
      this.listColumns = listColumns(settings);
      this.defaultColumns = defaultColumns(this.listColumns);
      this.shownColumns = shownColumnsFrom(this.savedColumns, this.listColumns, this.defaultColumns);
      this.dimensionOptions = (settings?.dimensionDetails ?? []).map(d => ({ value: d.code, label: d.label }));
      const fixed = fixedColumns(settings);
      this.leadColumn = fixed[0] ?? null;
      this.endColumn = fixed.length > 1 ? fixed[fixed.length - 1] : null;
      if (fixed.length) {
        this.fixedLabels = fixed.map(column => column.label);
      }
      const applied = settings ? this.applyHeld() : false;
      if (this.dropUnsupported() || applied) {
        this.load();
      }
      this.changeDetector.markForCheck();
    });
  }

  /** Puts the held filters, sort and page back once the settings are in; true when there was something to put back. */
  private applyHeld(): boolean {
    const held = this.held;
    this.held = null;
    if (!held) {
      return false;
    }
    if (held.statuses) this.statusFilter = held.statuses;
    if (held.dimensions) this.dimensionFilter = held.dimensions;
    if (held.owners) this.ownerFilter = held.owners;
    if ('sort' in held) this.sort = held.sort ?? null;
    if (held.page) this.page = held.page;
    return true;
  }

  ngOnDestroy(): void {
    this.settingsRequest?.unsubscribe();
    this.ownersRequest?.unsubscribe();
    this.request?.unsubscribe();
    clearTimeout(this.searchTimer);
  }

  /** Asks the API for the current page; a newer request replaces one still running. */
  load(): void {
    this.request?.unsubscribe();
    this.loading = true;
    this.error = null;
    this.serviceDown = false;
    this.remember();
    this.request = this.rubricService.searchRubrics(
      searchRequest(this.page, this.pageSize, this.search, this.statusFilter, this.dimensionFilter, this.ownerFilter, this.sort))
      .subscribe({
        next: page => {
          // a remembered page past the end (rubrics deleted or filtered away meanwhile): show the last one instead
          if (!page.content.length && this.page > 1 && page.totalPages > 0) {
            this.page = page.totalPages;
            this.load();
            return;
          }
          this.rows = page.content;
          this.rowMenus.clear();
          this.kpis = rubricKpis(page.statusCounts ?? {});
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
          this.serviceDown = error.unreachable;
          this.loading = false;
          this.changeDetector.markForCheck();
        }
      });
  }

  /**
   * The shown columns changed: a hidden column's filter is cleared, so the list is never filtered by a column the user
   * cannot see, and the choice is remembered.
   */
  columnsChanged(): void {
    const hidden = (key: string) => !this.shownColumns.includes(key);
    let cleared = false;
    if (this.statusFilter.length && hidden('status')) {
      this.statusFilter = [];
      cleared = true;
    }
    if (this.dimensionFilter.length && hidden('dimensions')) {
      this.dimensionFilter = [];
      cleared = true;
    }
    if (this.ownerFilter.length && hidden('rubricOwner')) {
      this.ownerFilter = [];
      cleared = true;
    }
    if (cleared) {
      this.filtersChanged();
    } else {
      this.remember();
    }
  }

  /** Saves what the list shows for the browser tab. Before the settings arrive, the saved column choice is kept as it was. */
  remember(): void {
    const held = this.held ?? {};
    saveListState(sessionStorage, {
      search: this.search, statuses: held.statuses ?? this.statusFilter, dimensions: held.dimensions ?? this.dimensionFilter,
      owners: held.owners ?? this.ownerFilter, sort: 'sort' in held ? held.sort ?? null : this.sort, page: held.page ?? this.page,
      pageSize: this.pageSize,
      columns: this.settings ? this.shownColumns : this.savedColumns, expanded: this.expanded
    });
  }

  get columns(): ListColumn[] {
    return this.shownColumns.map(key => this.listColumns.find(column => column.key === key)!).filter(Boolean);
  }

  /** The leading column's heading, and whether and by what it sorts; before the settings arrive, the rubric id. */
  get leadLabel(): string {
    return this.leadColumn?.label ?? this.text.rubricColumn;
  }
  get leadSort(): SortKey | null {
    return !this.settings ? 'rubricId' : this.leadColumn?.isSortable ? this.leadColumn.name : null;
  }
  get endLabel(): string {
    return this.endColumn?.label ?? this.text.actionsColumn;
  }

  /** True when the service's settings list a column of this name that sorts, or filters. */
  private columnAllows(name: string, what: 'isSortable' | 'isFilterable'): boolean {
    return (this.settings?.rubricListColumns ?? []).some(column => column.name === name && column[what]);
  }

  /**
   * Once the settings are in, a remembered sort or filter the service no longer offers is dropped, so the search
   * is not refused for it (a sort by rubricTitle from before titles stopped being sortable, say).
   */
  private dropUnsupported(): boolean {
    if (!this.settings?.rubricListColumns?.length) {
      return false;
    }
    let changed = false;
    if (this.sort && !this.columnAllows(this.sort.key, 'isSortable')) {
      this.sort = null;
      changed = true;
    }
    if (this.statusFilter.length && !this.columnAllows('status', 'isFilterable')) {
      this.statusFilter = [];
      changed = true;
    }
    if (this.dimensionFilter.length && !this.columnAllows('dimensions', 'isFilterable')) {
      this.dimensionFilter = [];
      changed = true;
    }
    if (this.ownerFilter.length && !this.columnAllows('rubricOwner', 'isFilterable')) {
      this.ownerFilter = [];
      changed = true;
    }
    if (changed) {
      this.page = 1;
    }
    return changed;
  }

  dimensionLabel(dimension: RubricDimension): string {
    return dimensionName(dimension, this.settings);
  }

  /** A column the template has no cell of its own for shows the row's field as it comes. */
  fieldValue(row: object | undefined, name: string): unknown {
    return (row as Record<string, unknown> | undefined)?.[name];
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
    const from = (this.page - 1) * this.pageSize + 1;
    return this.text.range(from, Math.min(this.page * this.pageSize, this.total), this.total);
  }

  latest(rubric: IRubricSearchResult): IRubricSearchVersion | undefined {
    return rubric.versions?.[0];
  }

  /**
   * Open only with more than one version to list: a rubric opened by hand can be left with one version, which its own
   * row already shows.
   */
  isOpen(rubric: IRubricSearchResult): boolean {
    if ((rubric.versions?.length ?? 0) < 2) {
      return false;
    }
    return rubric.rubricId in this.expanded ? this.expanded[rubric.rubricId] : this.statusFilter.length > 0;
  }

  toggle(rubric: IRubricSearchResult): void {
    this.expanded[rubric.rubricId] = !this.isOpen(rubric);
    this.remember();
  }

  /** Every status opens the V2 editor: a draft editable, a published or retired version locked. */
  versionLink(rubric: IRubricSearchResult, version: IRubricSearchVersion): string[] {
    return ['/rubrics-v2', rubric.rubricId, 'versions', version.semver];
  }

  setDimensionFilter(list: RubricDimension[]): void {
    this.dimensionFilter = list;
    this.filtersChanged();
  }

  setOwnerFilter(list: string[]): void {
    this.ownerFilter = list;
    this.filtersChanged();
  }

  setStatusFilter(list: RubricVersionStatus[]): void {
    this.statusFilter = list;
    this.filtersChanged();
  }

  /** Waits for typing to pause before asking the API. */
  searchChanged(): void {
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.filtersChanged(), SEARCH_DELAY_MS);
  }

  clearAll(): void {
    this.held = null;
    this.search = '';
    this.statusFilter = [];
    this.dimensionFilter = [];
    this.ownerFilter = [];
    this.filtersChanged();
  }

  clearSearch(): void {
    this.search = '';
    this.filtersChanged();
  }

  /** 1st click ascending, 2nd descending, 3rd back to the default order. */
  sortBy(key: SortKey): void {
    const s = this.sort;
    this.sort = !s || s.key !== key ? { key, dir: 'asc' } : s.dir === 'asc' ? { key, dir: 'desc' } : null;
    delete this.held?.sort;
    this.reload();
  }

  sortState(key: SortKey): 'ascending' | 'descending' | null {
    return this.sort?.key === key ? (this.sort.dir === 'asc' ? 'ascending' : 'descending') : null;
  }

  goTo(page: number): void {
    const target = Math.min(Math.max(page, 1), this.pages);
    if (target !== this.page) {
      this.page = target;
      delete this.held?.page;
      this.load();
    }
  }

  /** A new search or filter starts with no row opened or closed by hand; sorting and paging keep them. */
  private filtersChanged(): void {
    this.expanded = {};
    this.reload();
  }

  /** Back to the first page, and asks again. */
  reload(): void {
    this.page = 1;
    delete this.held?.page;
    this.load();
  }

  /** A row's ⋯ menu: New version on a published version, then Duplicate, View history and, with two versions or more, Compare. */
  rowMenu(rubric: IRubricSearchResult, version: IRubricSearchVersion): MenuSection<RowAction>[] {
    const canCompare = (rubric.versions?.length ?? 0) > 1;
    const key = `${rubric.rubricId}@${version.semver}|${version.status}|${canCompare}|${this.duplicating !== null}`;
    let menu = this.rowMenus.get(key);
    if (!menu) {
      menu = [[
        ...(version.status === 'PUBLISHED' ? [{ action: 'newVersion' as const, label: this.text.menu.newVersion, icon: 'add' as const, primary: true }] : []),
        { action: 'duplicate', label: this.text.menu.duplicate(version.semver), icon: 'copy', disabled: this.duplicating !== null },
        { action: 'history', label: this.text.menu.history, icon: 'history' },
        ...(canCompare ? [{ action: 'compare' as const, label: this.text.menu.compare, icon: 'compare' as const }] : [])
      ]];
      this.rowMenus.set(key, menu);
    }
    return menu;
  }

  rowAction(action: RowAction, rubric: IRubricSearchResult, version: IRubricSearchVersion, isRubricRow: boolean): void {
    switch (action) {
      case 'newVersion':
        void this.newVersion(rubric, version);
        break;
      case 'duplicate':
        this.duplicate(rubric, version);
        break;
      case 'history':
        this.openHistory(rubric, isRubricRow ? undefined : version.semver);
        break;
      case 'compare':
        void this.router.navigate(['/rubrics-v2', rubric.rubricId, 'compare'], { queryParams: { to: version.semver } });
        break;
    }
  }

  /** The editor's "New version" popup, a draft copy of this version; once created, opens the draft. */
  async newVersion(rubric: IRubricSearchResult, version: IRubricSearchVersion): Promise<void> {
    const semvers = (rubric.versions ?? []).map(existing => existing.semver);
    const created = await firstValueFrom(openNewVersion(this.dialog, {
      rubricId: rubric.rubricId,
      // named by its id, as the editor names it: a description runs up to 600 characters over several lines
      name: rubric.rubricId,
      fromSemver: version.semver,
      suggestedSemver: nextVersion(semvers.length ? semvers : [version.semver]),
      settings: this.settings
    }));
    if (created) {
      showToast(this.snackBar, RUBRIC_V2_TEXT.newVersion.created(created));
      void this.router.navigate(['/rubrics-v2', rubric.rubricId, 'versions', created]);
    }
  }

  /** The rubric's history in a popup; on a version row, filtered to that version. */
  openHistory(rubric: IRubricSearchResult, semver?: string): void {
    openRubricHistory(this.dialog, rubric, semver);
  }

  toggleDimensionPopover(key: string, event: MouseEvent): void {
    const chip = (event.currentTarget as HTMLElement).getBoundingClientRect();
    this.popoverAt = { top: chip.bottom + 6, left: chip.left };
    this.dimensionPopover = this.dimensionPopover === key ? null : key;
  }

  @HostListener('document:keydown.escape')
  closeDimensionPopover(): void {
    this.dimensionPopover = null;
  }

  /** Opens the copy in the new-rubric editor, unsaved, under a free id. */
  duplicate(rubric: IRubricSearchResult, version: IRubricSearchVersion | undefined): void {
    if (!version || this.duplicating) {
      return;
    }
    const { rubricId } = rubric, { semver } = version;
    this.duplicating = `${rubricId}@${semver}`;
    this.rubricService.getVersion(rubricId, semver).subscribe({
      next: detail => {
        this.duplicating = null;
        if (!detail.definition) {
          this.error = this.text.definitionUnreadable;
          return;
        }
        // shortcut: only the loaded page's ids are checked; a taken id is refused when the draft is saved
        let id = `${rubricId}-copy`;
        for (let n = 2; this.rows.some(other => other.rubricId === id); n++) {
          id = `${rubricId}-copy-${n}`;
        }
        void openInEditor(this.router, { ...detail.definition, id, semver: '1.0.0' },
          this.text.copyNotice(rubricId, semver), rubricId);
      },
      error: (error: RubricApiError) => {
        this.duplicating = null;
        this.error = error.message;
        this.changeDetector.markForCheck();
      }
    });
  }
}
