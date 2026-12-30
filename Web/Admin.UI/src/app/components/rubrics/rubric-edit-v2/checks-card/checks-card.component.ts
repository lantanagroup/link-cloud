import { CdkDrag, CdkDragDrop, CdkDropList, moveItemInArray } from '@angular/cdk/drag-drop';
import { afterNextRender, ChangeDetectionStrategy, Component, computed, effect, ElementRef, inject, Injector, input, output, signal, untracked } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';

import {
  IRubricCheck,
  IRubricDefinition,
  IRubricSettings,
  RubricDimension
} from '../../../../interfaces/validation/rubric.interface';
import { openConfirm } from '../../../core/confirm-dialog/confirm-dialog.component';
import { SearchPopoverComponent } from '../../../core/search-popover/search-popover.component';
import { showToast } from '../../../core/toast/toast';
import { DEFAULT_DIMENSIONS, RubricIssue } from '../../rubric-draft';
import { dimensionName } from '../../rubric-v2-shared/settings-labels';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { checkChanged, checkProblems, duplicateCheck, isDuplicateId, startCheck } from '../state/checks';
import { isNumericScoring } from '../state/scoring';
import { CheckRowComponent, OpenCheck } from './check-row.component';

/** A saved check, by identity, or a new one by a key of its own (`new-1`). */
type CheckKey = IRubricCheck | string;

const NO_ISSUES: RubricIssue[] = [];

/**
 * The Checks card (V8 mockup): one row per check in run order, which can be dragged to reorder, selected,
 * duplicated and removed. A row opens into the check editor, working on its own copy; several can be open
 * at once. Save check puts the copy into the draft (emitted as the whole changed definition); Cancel drops
 * it. Collapsing keeps the copy, and the row says it has unsaved changes.
 *
 * Built for rubrics with a hundred or more checks: each row is its own OnPush component, given only values
 * that keep their identity until they change, and what an open copy would be refused for is worked out
 * again only when that copy, or the checks around it, change (see `problemsFor`).
 */
@Component({
  selector: 'rb-checks-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkDropList, CdkDrag, CheckRowComponent, SearchPopoverComponent],
  templateUrl: './checks-card.component.html',
  styleUrls: ['../editor-cards.scss', './checks-card.component.scss']
})
export class ChecksCardComponent {
  readonly definition = input.required<IRubricDefinition>();
  readonly readOnly = input(false);
  readonly settings = input<IRubricSettings | null>(null);
  /** The draft's problems, from the store; a row shows the ones about its check. */
  readonly issues = input<RubricIssue[]>([]);
  /** The part of `issues` the service found ($validate or a refused save), for the open check forms. */
  readonly serverIssues = input<RubricIssue[]>([]);
  /** Changes when another version is opened, so open checks of the last one are dropped. */
  readonly resetKey = input<unknown>();
  /** Test check(s) is off: the scoring policy has a problem, and a test is scored with it. */
  readonly testBlocked = input(false);
  /** Named so a native `change` event bubbling from an input inside cannot be mistaken for it. */
  readonly definitionChange = output<IRubricDefinition>();
  /** Test check or Test checks: the checks to try against a sample, as they stand. */
  readonly test = output<IRubricCheck[]>();

  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private newCount = 0;
  /**
   * A key for each saved check's row that outlives the check object. Save check replaces the object with a copy;
   * tracking rows by the object would throw the row away and build it again, losing focus and the scroll position.
   */
  private readonly rowKeys = new WeakMap<IRubricCheck, number>();
  private rowCount = 0;

  protected readonly text = RUBRIC_V2_TEXT.checks;
  protected readonly editors = signal<ReadonlyMap<CheckKey, OpenCheck>>(new Map());
  protected readonly selected = signal<ReadonlySet<IRubricCheck>>(new Set());
  /** The search over the checks, on this page only: it hides rows, and never changes the draft. */
  protected readonly query = signal('');

  protected readonly checks = computed(() => this.definition().checks);
  /** Kept as the same array while the dimensions do not change, so typing a title re-renders no row. */
  protected readonly dimensions = computed(() => this.definition().dimensions);
  protected readonly numeric = computed(() => isNumericScoring(this.definition().scoringPolicy.type, this.settings()));
  protected readonly newRows = computed(() => {
    const count = this.checks().length;
    return [...this.editors()].filter(([key]) => typeof key === 'string').map(([key, entry], n) => ({ key: key as string, entry, index: count + n }));
  });
  /**
   * Check forms holding edits that are not in the draft yet: new checks not saved, and saved checks changed
   * but not saved again. Leaving the page would lose them, so the page asks first.
   */
  readonly unsavedChecks = computed(() => {
    let count = 0;
    for (const [key, entry] of this.editors()) {
      if (typeof key === 'string' || checkChanged(entry.draft, key)) {
        count++;
      }
    }
    return count;
  });
  /** The saved checks whose id holds every word of the search, whatever the case; null while there is no search. */
  protected readonly matching = computed<ReadonlySet<IRubricCheck> | null>(() => {
    const words = this.query().trim().toLowerCase().split(/\s+/).filter(Boolean);
    if (!words.length) {
      return null;
    }
    return new Set(this.checks().filter(check => {
      const id = check.id.toLowerCase();
      return words.every(word => id.includes(word));
    }));
  });
  /** The saved checks on screen: all of them, or the ones the search keeps. Bulk actions work on these. */
  protected readonly visibleChecks = computed(() => {
    const matching = this.matching();
    return matching ? this.checks().filter(check => matching.has(check)) : this.checks();
  });
  protected readonly anyOpen = computed(() => [...this.editors().values()].some(entry => entry.open));
  protected readonly selectedCount = computed(() => this.visibleChecks().reduce((n, check) => n + (this.selected().has(check) ? 1 : 0), 0));
  /** A selected check is open with edits not saved yet: Test checks would try the saved one, so it waits. */
  protected readonly selectedEditing = computed(() => {
    const editors = this.editors();
    return this.visibleChecks().some(check => {
      const entry = this.selected().has(check) ? editors.get(check) : undefined;
      return !!entry && checkChanged(entry.draft, check);
    });
  });
  protected readonly allSelected = computed(() => this.visibleChecks().length > 0 && this.selectedCount() === this.visibleChecks().length);
  /** Every check is selected, none hidden by a search: deleting empties the list, unsaved new checks too. */
  private readonly emptiesList = computed(() => !this.matching() && this.allSelected());
  /** What Delete removes: the selected checks, and the new ones not saved yet when it empties the list. */
  protected readonly deleteCount = computed(() => this.selectedCount() + (this.emptiesList() ? this.newRows().length : 0));
  /** "You've reached the limit of N checks" once the list is at the service's limit; null below it or without settings. */
  protected readonly limitText = computed(() => {
    const max = this.settings()?.maxChecks;
    return max && this.checks().length + this.newRows().length >= max ? this.text.limitReached(max) : null;
  });
  protected readonly atLimit = computed(() => this.limitText() !== null);
  /** "Turned on: 2 errors, 3 warnings", from the saved checks. */
  protected readonly turnedOn = computed(() => {
    const totals = { errors: 0, warnings: 0, infos: 0 };
    for (const check of this.checks()) {
      if (check.enabled === false) {
        continue;
      }
      if (check.severityOverride === 'ERROR') {
        totals.errors++;
      } else if (check.severityOverride === 'WARNING') {
        totals.warnings++;
      } else if (check.severityOverride === 'INFORMATION') {
        totals.infos++;
      }
    }
    return totals;
  });

  /**
   * The store's issues by check position. The store works them out again on every edit (a title keystroke
   * too), so a row's list is reused when its messages are the same, and its row is not re-rendered.
   */
  private lastIssues = new Map<number, RubricIssue[]>();
  protected readonly issuesByIndex = computed(() => this.lastIssues = byCheck(this.issues(), this.lastIssues));
  /** The service's own findings, the same way: shown in an open check's form, as they cannot be worked out there. */
  private lastServerIssues = new Map<number, RubricIssue[]>();
  private readonly serverIssuesByIndex = computed(() => this.lastServerIssues = byCheck(this.serverIssues(), this.lastServerIssues));

  /** What each open copy would be refused for, remembered until the copy or the checks around it change. */
  private readonly problemCache = new WeakMap<IRubricCheck, {
    index: number; checks: IRubricCheck[]; dimensions: RubricDimension[]; type: string; settings: IRubricSettings | null; problems: RubricIssue[];
  }>();

  constructor() {
    effect(() => {
      this.resetKey();
      untracked(() => {
        this.editors.set(new Map());
        this.selected.set(new Set());
        this.query.set('');
      });
    });
  }

  protected rowIssues(index: number): RubricIssue[] {
    return this.issuesByIndex().get(index) ?? NO_ISSUES;
  }

  protected rowServerIssues(index: number): RubricIssue[] {
    return this.serverIssuesByIndex().get(index) ?? NO_ISSUES;
  }

  protected problemsFor(draft: IRubricCheck | undefined, index: number): RubricIssue[] {
    if (!draft) {
      return NO_ISSUES;
    }
    const definition = this.definition();
    const settings = this.settings();
    const hit = this.problemCache.get(draft);
    if (hit && hit.index === index && hit.checks === definition.checks && hit.dimensions === definition.dimensions
      && hit.type === definition.scoringPolicy.type && hit.settings === settings) {
      return hit.problems;
    }
    const found = checkProblems(draft, index, definition, settings);
    const problems = found.length ? found : NO_ISSUES;
    this.problemCache.set(draft, { index, checks: definition.checks, dimensions: definition.dimensions, type: definition.scoringPolicy.type, settings, problems });
    return problems;
  }

  // ---- open, collapse, edit

  /**
   * Opens the check at `index` with its problems shown, and brings it into view once it has rendered.
   * For the issues card's Go to.
   */
  reveal(index: number): void {
    const check = this.checks()[index];
    if (!check) {
      return;
    }
    if (this.matching() && !this.matching()!.has(check)) {
      this.query.set(''); // the search would hide the check asked for
    }
    const entry = this.editors().get(check) ?? this.opened(check, index);
    this.patch(check, { ...entry, open: true, tried: true });
    afterNextRender(() => this.host.nativeElement.querySelector(`[data-check-index="${index}"]`)
      ?.scrollIntoView({ behavior: 'smooth', block: 'start' }), { injector: this.injector });
  }

  protected toggle(key: CheckKey, index: number): void {
    const entry = this.editors().get(key);
    if (entry?.open) {
      this.collapse(key);
    } else if (entry) {
      this.patch(key, { ...entry, open: true });
    } else if (typeof key !== 'string') {
      this.patch(key, this.opened(key, index));
    }
  }

  protected expandAll(): void {
    const next = new Map(this.editors());
    const shown = this.matching();
    this.checks().forEach((check, index) => {
      if (shown && !shown.has(check)) {
        return;
      }
      const entry = next.get(check);
      if (!entry?.open) {
        next.set(check, entry ? { ...entry, open: true } : this.opened(check, index));
      }
    });
    for (const [key, entry] of next) {
      if (typeof key === 'string' && !entry.open) {
        next.set(key, { ...entry, open: true });
      }
    }
    this.editors.set(next);
  }

  protected collapseAll(): void {
    const next = new Map(this.editors());
    for (const [key, entry] of next) {
      if (typeof key !== 'string' && !checkChanged(entry.draft, key)) {
        next.delete(key);
      } else if (entry.open) {
        next.set(key, { ...entry, open: false });
      }
    }
    this.editors.set(next);
  }

  protected edit(key: CheckKey, draft: IRubricCheck): void {
    const entry = this.editors().get(key);
    if (entry) {
      this.patch(key, { ...entry, draft });
    }
  }

  /** Cancel or Close: the open copy is dropped. */
  protected discard(key: CheckKey): void {
    const editors = new Map(this.editors());
    editors.delete(key);
    this.editors.set(editors);
  }

  protected rowKey(check: IRubricCheck): number {
    let key = this.rowKeys.get(check);
    if (key === undefined) {
      key = ++this.rowCount;
      this.rowKeys.set(check, key);
    }
    return key;
  }

  /**
   * Puts the open copy into the draft, unless something stops it; then shows what. The check stays open, where it
   * was on screen, with focus on its row.
   */
  protected save(key: CheckKey, index: number): void {
    const entry = this.editors().get(key);
    if (!entry || this.readOnly()) {
      return;
    }
    // a new check is judged as if added after the saved ones, whichever new row it is
    const problems = this.problemsFor(entry.draft, typeof key === 'string' ? this.checks().length : index);
    if (problems.length) {
      this.patch(key, { ...entry, tried: true });
      this.toast(problems.some(isDuplicateId) ? this.text.idMustDiffer : this.text.fillInToSave);
      return;
    }
    const saved = structuredClone(entry.draft);
    const checks = [...this.checks()];
    const row = this.rowElement(key, index);
    const top = row?.getBoundingClientRect().top;
    if (typeof key === 'string') {
      checks.push(saved);
    } else {
      checks[index] = saved;
      // the same row goes on showing the check: it is not built again
      this.rowKeys.set(saved, this.rowKey(key));
    }
    const editors = new Map(this.editors());
    editors.delete(key);
    editors.set(saved, { draft: structuredClone(saved), open: true, tried: false });
    this.editors.set(editors);
    if (typeof key !== 'string' && this.selected().has(key)) {
      this.selected.set(new Set([...this.selected()].map(check => check === key ? saved : check)));
    }
    this.emitChecks(checks);
    this.toast(this.text.savedCheck(this.nameOf(saved)));
    this.keepInPlace(checks.indexOf(saved), top);
  }

  /** A saved check's row (by its place) or a new check's row (by its key). */
  private rowElement(key: CheckKey, index: number): HTMLElement | null {
    const selector = typeof key === 'string' ? `[data-new-key="${key}"]` : `[data-check-index="${index}"]`;
    return this.host.nativeElement.querySelector<HTMLElement>(selector);
  }

  /**
   * After a save has rendered: scrolls back by however far the row moved (a new check's row is rebuilt in the saved
   * list), and puts focus on its row, since the button that had it may be gone or disabled.
   */
  private keepInPlace(index: number, top: number | undefined): void {
    afterNextRender(() => {
      const row = this.host.nativeElement.querySelector<HTMLElement>(`[data-check-index="${index}"]`);
      if (!row) {
        return;
      }
      const moved = top === undefined ? 0 : row.getBoundingClientRect().top - top;
      if (moved) {
        row.ownerDocument.defaultView?.scrollBy({ top: moved, behavior: 'instant' });
      }
      row.querySelector<HTMLElement>('.tog')?.focus({ preventScroll: true });
    }, { injector: this.injector });
  }

  // ---- list actions

  /**
   * Opens a form for a new check after the others, brought up to just below the sticky header so the whole form
   * shows, with focus in its first field (the check id), so the user can start typing.
   */
  protected addCheck(): void {
    if (this.atLimit() || this.readOnly()) {
      return;
    }
    const key = `new-${++this.newCount}`;
    this.patch(key, { draft: startCheck(this.definition(), this.settings()), open: true, tried: false });
    afterNextRender(() => {
      const row = this.rowElement(key, -1);
      row?.scrollIntoView({ behavior: 'smooth', block: 'start' });
      row?.querySelector<HTMLElement>('.editor .control:not(:disabled)')?.focus({ preventScroll: true });
    }, { injector: this.injector });
  }

  protected duplicate(index: number): void {
    if (this.atLimit()) {
      return;
    }
    const checks = [...this.checks()];
    checks.splice(index + 1, 0, duplicateCheck(checks[index], checks));
    this.emitChecks(checks);
    this.toast(this.text.duplicated);
  }

  protected reorder(event: CdkDragDrop<unknown>): void {
    if (event.previousIndex === event.currentIndex) {
      return;
    }
    const checks = [...this.checks()];
    moveItemInArray(checks, event.previousIndex, event.currentIndex);
    this.emitChecks(checks);
    this.toast(this.text.movedTo(this.nameOf(checks[event.currentIndex]), event.currentIndex + 1));
  }

  protected toggleSelected(check: IRubricCheck): void {
    const next = new Set(this.selected());
    if (next.has(check)) {
      next.delete(check);
    } else {
      next.add(check);
    }
    this.selected.set(next);
  }

  protected toggleSelectAll(): void {
    const visible = this.visibleChecks();
    const next = new Set(this.selected());
    visible.forEach(check => this.allSelected() ? next.delete(check) : next.add(check));
    this.selected.set(next);
  }

  /** Test checks: the selected checks on screen (the button is off when none is, or one has edits not saved). */
  protected testShown(): void {
    if (!this.selectedCount() || this.selectedEditing() || this.testBlocked()) {
      return;
    }
    this.test.emit(this.visibleChecks().filter(check => this.selected().has(check)));
  }

  /**
   * Deletes the selected checks on screen. When that is every check (no search hiding any), the new checks not
   * saved yet go too: the user asked for an empty list, and a lone unsaved row left behind would have no
   * Select all or Delete to clear it.
   */
  protected removeSelected(): void {
    const targets = this.visibleChecks().filter(check => this.selected().has(check));
    this.confirmRemove(targets, this.emptiesList() ? this.newRows().map(row => row.key) : []);
  }

  /** Asks first, then removes the checks from the draft, with their open copies and selection, and the given new rows. */
  protected confirmRemove(targets: IRubricCheck[], newKeys: string[] = []): void {
    if (!targets.length || this.readOnly()) {
      return;
    }
    const count = targets.length + newKeys.length;
    const one = count === 1;
    openConfirm(this.dialog, {
      title: this.text.deleteTitle(count),
      subject: one ? this.nameOf(targets[0]) : undefined,
      message: this.text.deleteMessage(one),
      confirmText: this.text.deleteConfirm(count),
      tone: 'danger'
    }).subscribe(confirmed => {
      if (!confirmed) {
        return;
      }
      const gone = new Set(targets);
      const editors = new Map(this.editors());
      targets.forEach(check => editors.delete(check));
      newKeys.forEach(key => editors.delete(key));
      this.editors.set(editors);
      this.selected.set(new Set([...this.selected()].filter(check => !gone.has(check))));
      this.emitChecks(this.checks().filter(check => !gone.has(check)));
      this.toast(one ? this.text.removedOne(this.nameOf(targets[0])) : this.text.removedMany(count));
    });
  }

  /** "Add it to the rubric", from a check whose dimension the rubric does not score. */
  protected addDimension(dimension: RubricDimension): void {
    const order = this.settings()?.dimensions?.length ? this.settings()!.dimensions : DEFAULT_DIMENSIONS;
    const wanted = new Set([...this.definition().dimensions, dimension]);
    this.definitionChange.emit({ ...this.definition(), dimensions: order.filter(candidate => wanted.has(candidate)) });
    this.toast(this.text.dimensionAdded(dimensionName(dimension, this.settings())));
  }

  private nameOf(check: IRubricCheck): string {
    return check.id.trim() || this.text.untitled;
  }

  private toast(message: string): void {
    showToast(this.snackBar, message);
  }

  /** A saved check opened: a copy to edit, with its problems shown straight away if it already has some. */
  private opened(check: IRubricCheck, index: number): OpenCheck {
    return { draft: structuredClone(check), open: true, tried: this.rowIssues(index).length > 0 };
  }

  /** A check with nothing changed closes; one with edits stays in memory, marked unsaved. */
  private collapse(key: CheckKey): void {
    const entry = this.editors().get(key);
    if (!entry) {
      return;
    }
    if (typeof key !== 'string' && !checkChanged(entry.draft, key)) {
      this.discard(key);
    } else {
      this.patch(key, { ...entry, open: false });
    }
  }

  private patch(key: CheckKey, entry: OpenCheck): void {
    this.editors.set(new Map(this.editors()).set(key, entry));
  }

  private emitChecks(checks: IRubricCheck[]): void {
    this.definitionChange.emit({ ...this.definition(), checks });
  }
}

/**
 * Issues grouped by the check they are about. A check's list is the one from `before` when its messages have not
 * changed, so OnPush rows whose issues are the same are not re-rendered.
 */
function byCheck(issues: RubricIssue[], before: ReadonlyMap<number, RubricIssue[]>): Map<number, RubricIssue[]> {
  const grouped = new Map<number, RubricIssue[]>();
  for (const issue of issues) {
    if (issue.checkIndex !== undefined) {
      grouped.set(issue.checkIndex, [...(grouped.get(issue.checkIndex) ?? []), issue]);
    }
  }
  const same = (a: RubricIssue[], b: RubricIssue[]) => a.length === b.length && a.every((issue, i) => issue.message === b[i].message);
  for (const [index, list] of grouped) {
    const earlier = before.get(index);
    if (earlier && same(earlier, list)) {
      grouped.set(index, earlier);
    }
  }
  return grouped;
}
