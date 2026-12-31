import { DOCUMENT } from '@angular/common';
import {
  afterNextRender, ChangeDetectionStrategy, Component, computed, DestroyRef, effect, ElementRef, inject, Injector, signal, viewChild
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom, Subscription } from 'rxjs';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';

import { IRubricCheck, RubricDefinitionFormat } from '../../../interfaces/validation/rubric.interface';
import type { CheckTestData } from '../rubric-dry-run-v2/rubric-dry-run-v2.component';
import { RubricApiError } from '../../../services/gateway/validation/rubric.service';
import { compareVersions, FIRST_SEMVER, newDefinition, nextVersion, RubricIssue } from '../rubric-draft';
import { deletingRemovesRubric, planAction } from '../rubric-lifecycle';
import { takeEditorDefinition, takeEditorErrors, takeEditorNotice } from '../rubric-editor/rubric-editor-state';
import { showToast } from '../../core/toast/toast';
import { openRubricHistory } from '../rubric-history-dialog/rubric-history-dialog.component';
import { loadFonts } from '../rubric-list-v2/rubric-list-v2.component';
import { RubricMenuAction } from '../rubric-v2-shared/rubric-v2-actions';
import { RUBRIC_V2_TEXT } from '../rubric-v2-shared/rubric-v2-text.constants';
import { ServiceDownComponent } from '../rubric-v2-shared/service-down/service-down.component';
import { ChecksCardComponent } from './checks-card/checks-card.component';
import { RUBRIC_EDITOR_API } from './data/rubric-editor-api';
import { EditorHeaderComponent } from './editor-header/editor-header.component';
import { openImportDialog } from './import-dialog/import-dialog.component';
import { IssuesCardComponent } from './issues-card/issues-card.component';
import { openLeaveDialog } from './leave-dialog/leave-dialog.component';
import { LifecycleDialogData, openLifecycleDialog } from './lifecycle-dialog/lifecycle-dialog.component';
import type { LeaveConfirmable } from './leave.guard';
import { NewVersionData, openNewVersion } from './new-version-dialog/new-version-dialog.component';
import { OverviewCardComponent } from './overview-card/overview-card.component';
import { openRubricExists } from './rubric-exists-dialog/rubric-exists-dialog.component';
import { openSaveConflict } from './save-conflict-dialog/save-conflict-dialog.component';
import { SideRailComponent } from './side-rail/side-rail.component';
import { keptOwnIds } from './state/import';
import { LifecycleOutcome, ReadinessItem, RubricEditorStore, SaveOutcome } from './state/rubric-editor.store';
import { toSaved } from './state/scoring';

/**
 * The V2 rubric editor, for every status: 
    *-> a draft is editable, 
    *-> a published or retired version is shown with the same layout, locked.
 * This page owns the state (RubricEditorStore) and handles what its
 * presentational children emit. Route: /rubrics-v2/:rubricId/versions/:semver, or /rubrics-v2/-/new for a rubric
 * not saved yet (blank, or a copy or import handed over through openInEditor).
 */
@Component({
  selector: 'app-rubric-edit-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, EditorHeaderComponent, IssuesCardComponent, OverviewCardComponent, ChecksCardComponent, SideRailComponent, ServiceDownComponent],
  providers: [RubricEditorStore],
  // the browser's own "Leave site?" prompt, for closing the tab, refreshing or typing another address
  host: { '(window:beforeunload)': 'onBeforeUnload($event)' },
  templateUrl: './rubric-edit-page.component.html',
  styleUrl: './rubric-edit-page.component.scss'
})
export class RubricEditPageComponent implements LeaveConfirmable {
  protected readonly store = inject(RubricEditorStore);
  private readonly api = inject(RUBRIC_EDITOR_API);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialog = inject(MatDialog);
  private readonly injector = inject(Injector);
  private readonly document = inject(DOCUMENT);
  private readonly checksCard = viewChild(ChecksCardComponent);
  private readonly header = viewChild(EditorHeaderComponent, { read: ElementRef });
  private readonly headSentinel = viewChild<ElementRef<HTMLElement>>('headSentinel');
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  /** The page has scrolled past the top: the header sits over the cards. */
  protected readonly headStuck = signal(false);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly text = RUBRIC_V2_TEXT.page;
  protected readonly alertText = RUBRIC_V2_TEXT.settingsAlert;
  private readonly messages = RUBRIC_V2_TEXT.messages;
  private readonly saveText = RUBRIC_V2_TEXT.save;
  private readonly publishText = RUBRIC_V2_TEXT.publish;
  private readonly retireText = RUBRIC_V2_TEXT.retire;
  private readonly deleteText = RUBRIC_V2_TEXT.delete;

  private readonly issuesOpen = signal(false);
  /** Check forms with edits not yet saved into the draft; the Checks card is there only once a draft has loaded. */
  private readonly unsavedChecks = computed(() => this.checksCard()?.unsavedChecks() ?? 0);
  /** Work that leaving the page would lose. */
  protected readonly hasUnsavedWork = computed(() => this.store.dirty() || this.unsavedChecks() > 0);
  /** The issues card is shown once asked for, and goes away by itself when nothing is left to fix. */
  protected readonly showIssues = computed(() => this.issuesOpen() && !this.store.readOnly() && this.store.issues().length > 0);
  /** A new rubric's id and version as last checked with the service, so leaving the same pair again asks nothing. */
  private checkedIds: string | null = null;
  private idCheck?: Subscription;
  /**
   * The page is leaving for a reason the user chose (a version just created, or this draft deleted): any work here was
   * given up knowingly, so leaving asks nothing.
   */
  private leaveWithoutAsking = false;

  constructor() {
    // the mockup's Figtree and Montserrat, as on the list page (opening the editor straight from a link skips the list)
    loadFonts(this.document);
    effect(onCleanup => this.followHeader(onCleanup));
    inject(ActivatedRoute).paramMap.pipe(takeUntilDestroyed()).subscribe(params => {
      // the route reuses this page for another version (e.g. after + New version)
      this.leaveWithoutAsking = false;
      this.checkedIds = null;
      this.idCheck?.unsubscribe();
      const rubricId = params.get('rubricId');
      if (rubricId) {
        this.store.load(rubricId, params.get('semver') ?? '');
        return;
      }
      // /rubrics-v2/-/new: a copy or an import handed over by the page that sent us here, or a blank rubric
      const definition = takeEditorDefinition() ?? newDefinition();
      const errors = takeEditorErrors();
      this.store.loadNew(definition, errors);
      if (errors.length > 0) {
        this.openIssues();
      }
      if (!definition.id) {
        afterNextRender(() => this.document.querySelector<HTMLInputElement>('#ov-id')?.focus(), { injector: this.injector });
      }
      const notice = takeEditorNotice();
      if (notice) {
        showToast(this.snackBar, notice, 6000);
      }
    });
  }

  onAction(action: RubricMenuAction): void {
    const version = this.store.version();
    if (!version) {
      return;
    }
    switch (action) {
      case 'export-yaml':
      case 'export-json':
        this.exportFile(action === 'export-yaml' ? 'yaml' : 'json');
        return;
      case 'copy':
        this.copyToClipboard();
        return;
      case 'compare':
        void this.router.navigate(['/rubrics-v2', version.rubricId, 'compare'], { queryParams: { to: version.semver } });
        return;
      case 'history':
        // the list page's "History of changes" popup, starting on this version
        openRubricHistory(this.dialog, this.store.rubric() ?? { rubricId: version.rubricId }, version.semver);
        return;
      case 'retire':
        void this.retire();
        return;
      case 'delete':
        void this.deleteDraft();
        return;
      case 'import':
        void this.importIntoDraft();
        return;
    }
  }

  /**
   * Save draft. What the service would refuse is caught here first and pointed at, rather than sent.
   * The first save of a new rubric opens it at its own address, unless the save is part of leaving the page
   * (`openCreated` false). Answers whether the draft ended up saved, for leaving the page after Save changes.
   */
  async saveDraft(force = false, openCreated = true): Promise<boolean> {
    const draft = this.store.draft();
    if (!draft || this.store.saving()) {
      return false;
    }
    const problems = this.store.issues().length;
    if (problems) {
      showToast(this.snackBar, this.saveText.fixFirst(problems), 5000);
      this.openIssues();
      return false;
    }
    const isNew = this.store.isNew();
    return this.onSaved(await this.store.save(force), isNew ? draft.id : null, openCreated);
  }

  /**
   * Answers whether the draft ended up saved. `createdId` is set when the save created the rubric version, which
   * then opens at its own address when `openCreated`.
   */
  private onSaved(outcome: SaveOutcome, createdId: string | null, openCreated: boolean): Promise<boolean> | boolean {
    switch (outcome.kind) {
      case 'saved':
        showToast(this.snackBar, this.saveText.saved(outcome.semver));
        if (createdId && openCreated) {
          void this.router.navigate(['/rubrics-v2', createdId, 'versions', outcome.semver], { replaceUrl: true });
        }
        return true;
      case 'conflict':
        if (createdId) {
          // the first save is sent only if the version does not exist yet
          showToast(this.snackBar, this.saveText.exists(createdId, this.store.draft()?.semver ?? ''), 6000);
          this.scrollTo('overview');
          return false;
        }
        return this.resolveConflict();
      case 'locked':
        showToast(this.snackBar, this.saveText.locked, 6000);
        this.store.reload();
        return false;
      case 'invalid':
        // the store has placed the service's errors on the fields; the issues card lists them
        if (outcome.errors.length) {
          showToast(this.snackBar, this.saveText.invalid, 6000);
          this.openIssues();
        } else {
          showToast(this.snackBar, this.saveText.failed(outcome.message), 6000);
        }
        return false;
      case 'failed':
        showToast(this.snackBar, this.saveText.failed(outcome.message), 6000);
        return false;
    }
  }

  /**
   * Someone saved the draft after it was opened: reload theirs, replace it with ours, or leave both as they are.
   * Answers whether ours ended up saved.
   */
  private async resolveConflict(): Promise<boolean> {
    const version = this.store.version()!;
    const name = version.rubricId;
    const choice = await firstValueFrom(openSaveConflict(this.dialog, { name, semver: version.semver }));
    if (choice === 'overwrite') {
      return this.saveDraft(true);
    }
    if (choice === 'reload') {
      this.store.reload();
      showToast(this.snackBar, this.saveText.reloaded);
    }
    return false;
  }

  /**
   * Publish version. Offered only when the checklist is clear, so the draft is saved and has had a dry run. Open check
   * edits would be lost, so they are finished first. The confirmation repeats the lifecycle rules' warnings
   * (planAction, shared with the V1 page); the service still has the last word. Once published, the list opens.
   */
  async publish(): Promise<void> {
    const version = this.store.version();
    if (!version || !this.store.canPublish() || this.store.busy()) {
      return;
    }
    if (this.unsavedChecks() > 0) {
      showToast(this.snackBar, this.publishText.finishChecks, 5000);
      this.scrollTo('checks');
      return;
    }
    const rubric = this.store.rubric();
    const enabledChecks = this.store.checks().filter(check => check.enabled !== false).length;
    const plan = planAction('publish', version.rubricId, version, rubric, this.store.settings(), enabledChecks);
    if (plan.blocked) {
      showToast(this.snackBar, plan.blocked, 6000);
      return;
    }
    if (!await this.confirmLifecycle({
      title: this.publishText.title(version.semver), message: this.publishText.locks, warnings: plan.warnings, confirm: this.publishText.confirm
    })) {
      return;
    }
    this.report(await this.store.publish(), this.publishText.published, this.publishText.refused, this.publishText.failed);
  }

  /**
   * Retire, from the More menu (published versions only): the version stops being used and is kept for the record.
   * Once retired, the list opens.
   */
  async retire(): Promise<void> {
    const version = this.store.version();
    if (!version || this.store.isNew() || version.status !== 'PUBLISHED' || this.store.busy()) {
      return;
    }
    const plan = planAction('retire', version.rubricId, version, this.store.rubric(), this.store.settings());
    if (plan.blocked) {
      showToast(this.snackBar, plan.blocked, 6000);
      return;
    }
    if (!await this.confirmLifecycle({
      title: this.retireText.title(version.semver),
      message: this.retireText.published,
      warnings: plan.warnings,
      confirm: this.retireText.confirm,
      typeToConfirm: plan.typeToConfirm
    })) {
      return;
    }
    this.report(await this.store.retire(), this.retireText.retired, this.retireText.refused, this.retireText.failed);
  }

  /**
   * Delete, from the More menu (drafts only). Afterwards the list opens, as in the mockup; when this was the rubric's
   * only version the rubric is gone with it.
   */
  async deleteDraft(): Promise<void> {
    const version = this.store.version();
    if (!version || this.store.isNew() || version.status !== 'DRAFT' || this.store.busy()) {
      return;
    }
    const rubric = this.store.rubric();
    const name = version.rubricId;
    if (!await this.confirmLifecycle({
      title: this.deleteText.title(version.semver),
      message: deletingRemovesRubric(rubric) ? this.deleteText.onlyVersion(name) : this.deleteText.removed(name),
      warnings: this.hasUnsavedWork() ? [RUBRIC_V2_TEXT.lifecycle.unsavedLost] : [],
      confirm: this.deleteText.confirm
    })) {
      return;
    }
    const outcome = await this.store.deleteDraft();
    switch (outcome.kind) {
      case 'done':
        // back to the list, where the user picks what to do next; the address of a deleted draft leads
        // nowhere, so it is replaced and Back doesn't return to it
        this.leaveWithoutAsking = true;
        showToast(this.snackBar, outcome.rubricGone ? this.deleteText.rubricDeleted(version.rubricId) : this.deleteText.deleted(outcome.semver));
        void this.router.navigate(['/rubrics-v2'], { replaceUrl: true });
        return;
      case 'changed':
        showToast(this.snackBar, this.deleteText.changed, 8000);
        return;
      case 'refused':
        showToast(this.snackBar, this.deleteText.refused(outcome.message), 8000);
        return;
      case 'failed':
        showToast(this.snackBar, this.deleteText.failed(outcome.message), 6000);
        return;
    }
  }

  private confirmLifecycle(data: LifecycleDialogData): Promise<boolean> {
    return firstValueFrom(openLifecycleDialog(this.dialog, data));
  }

  /** How a publish or retire ended: done goes to the list; a refusal or failure stays here and says why. */
  private report(outcome: LifecycleOutcome, done: (semver: string) => string, refused: (reason: string) => string,
                 failed: (reason: string) => string): void {
    switch (outcome.kind) {
      case 'done':
        // the work on this version is finished: back to the list, where the new status shows; Back reopens the version
        showToast(this.snackBar, done(outcome.semver));
        this.leaveWithoutAsking = true;
        void this.router.navigate(['/rubrics-v2']);
        return;
      case 'refused':
        showToast(this.snackBar, refused(outcome.message), 8000);
        return;
      case 'failed':
        showToast(this.snackBar, failed(outcome.message), 6000);
        return;
      case 'changed':
        // answered only to a delete, which sends the draft's checksum; publish and retire send none
        return;
    }
  }

  /**
   * Asked by the route guard before leaving. With unsaved work: Save changes leaves once the draft is saved (a
   * conflict or a refusal keeps the user here, with the reason shown), Discard changes leaves, closing stays.
   */
  async canLeave(): Promise<boolean> {
    if (this.leaveWithoutAsking || !this.hasUnsavedWork()) {
      return true;
    }
    const canSave = this.store.dirty() && !this.store.saving();
    const choice = await firstValueFrom(openLeaveDialog(this.dialog, { canSave, unsavedChecks: this.unsavedChecks() }));
    if (choice === 'discard') {
      return true;
    }
    // a new rubric saved on the way out is not opened: the user is going where they clicked
    return choice === 'save' && this.saveDraft(false, false);
  }

  /**
   * Focus left a new rubric's id or version field. With both filled in (and well formed), the service says whether
   * the id is already a rubric's; if so, a new rubric can't have it, and the user chooses what to do.
   */
  onIdsLeft(): void {
    const draft = this.store.draft();
    if (!draft || !this.store.isNew()) {
      return;
    }
    const id = draft.id.trim();
    const semver = draft.semver.trim();
    const pair = `${id}|${semver}`;
    const malformed = this.store.issues().some(issue => issue.field === 'id' || issue.field === 'semver');
    if (!id || !semver || malformed || pair === this.checkedIds) {
      return;
    }
    this.idCheck?.unsubscribe();
    this.idCheck = this.api.checkIdAndSemver(id, semver).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: check => {
        this.checkedIds = pair;
        if (check.id.exists) {
          void this.onExistingId(id, check.suggestedSemver);
        }
      },
      // nothing to say: Save draft still refuses a version that exists, and says so
      error: () => undefined
    });
  }

  private async onExistingId(rubricId: string, suggestedSemver: string): Promise<void> {
    const choice = await firstValueFrom(openRubricExists(this.dialog, { id: rubricId }));
    if (choice === 'new-version') {
      await this.newVersionOfExisting(rubricId, suggestedSemver);
    } else {
      this.restartNewRubric();
    }
  }

  /**
   * A new rubric after all (Continue, closing the popup, or Cancel on the New version popup): the taken id is cleared
   * so the user types another, and the version goes back to 1.0.0, where every new rubric starts.
   */
  private restartNewRubric(): void {
    // the popup answered after the user left the page: nothing is left to restart
    if (this.destroyRef.destroyed) {
      return;
    }
    const draft = this.store.draft();
    if (draft) {
      this.store.setDraft({ ...draft, id: '', semver: FIRST_SEMVER });
    }
    this.checkedIds = null;
    afterNextRender(() => this.document.querySelector<HTMLInputElement>('#ov-id')?.focus(), { injector: this.injector });
  }

  /** The "New version" popup for an existing rubric, copying its newest version. Cancelled: back to a new rubric. */
  private async newVersionOfExisting(rubricId: string, suggestedSemver: string): Promise<void> {
    try {
      const rubric = await firstValueFrom(this.api.getRubric(rubricId));
      const semvers = (rubric.versions ?? []).map(version => version.semver);
      if (!semvers.length) {
        throw new Error(RUBRIC_V2_TEXT.newVersion.noVersions);
      }
      const newest = semvers.reduce((a, b) => compareVersions(a, b) >= 0 ? a : b);
      if (!await this.createVersion({ rubricId, name: rubricId, fromSemver: newest, suggestedSemver })) {
        this.restartNewRubric();
      }
    } catch (error) {
      // the id is still taken: ask again the next time the fields are left
      this.checkedIds = null;
      showToast(this.snackBar, RUBRIC_V2_TEXT.newVersion.failed(error instanceof Error ? error.message : String(error)), 6000);
    }
  }

  /** + New version on a published or retired version: a draft copy of this one. */
  newVersion(): void {
    const version = this.store.version();
    if (!version) {
      return;
    }
    const semvers = (this.store.rubric()?.versions ?? []).map(existing => existing.semver);
    void this.createVersion({
      rubricId: version.rubricId,
      name: version.rubricId,
      fromSemver: version.semver,
      suggestedSemver: nextVersion(semvers.length ? semvers : [version.semver])
    });
  }

  /** Opens the popup; once it has created the draft, goes to it. Answers whether a draft was created. */
  private async createVersion(data: Omit<NewVersionData, 'settings'>): Promise<boolean> {
    const created = await firstValueFrom(openNewVersion(this.dialog, { ...data, settings: this.store.settings() }));
    if (!created) {
      return false;
    }
    showToast(this.snackBar, RUBRIC_V2_TEXT.newVersion.created(created));
    this.leaveWithoutAsking = true;
    void this.router.navigate(['/rubrics-v2', data.rubricId, 'versions', created]);
    return true;
  }

  /** With unsaved work, the browser asks before the tab is closed or reloaded (it words the prompt itself). */
  onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedWork()) {
      event.preventDefault();
      // older Chromium and Safari still need returnValue set to show the prompt
      event.returnValue = '';
    }
  }

  /**
   * Keeps what sits under the sticky header clear of it: the side rail sticks below it (--rv2-head-h), and every
   * scroll into view (the rail's checklist, Go to, a revealed check, a focused field) stops below it, through the
   * window's scroll-padding. Also tells the header once the page has scrolled under it.
   */
  private followHeader(onCleanup: (cleanup: () => void) => void): void {
    const header = this.header()?.nativeElement as HTMLElement | undefined;
    const sentinel = this.headSentinel()?.nativeElement;
    if (!header || !sentinel) {
      return;
    }
    const root = this.document.documentElement;
    const measure = () => {
      const height = header.offsetHeight;
      this.host.nativeElement.style.setProperty('--rv2-head-h', `${height}px`);
      root.style.scrollPaddingTop = `${height + 16}px`;
    };
    // now, then whenever the header changes height (its buttons wrap on a narrow window, the unsaved mark comes and goes)
    measure();
    const resize = new ResizeObserver(measure);
    resize.observe(header);
    const scrolled = new IntersectionObserver(([entry]) => this.headStuck.set(!entry.isIntersecting));
    scrolled.observe(sentinel);
    onCleanup(() => {
      resize.disconnect();
      scrolled.disconnect();
      root.style.removeProperty('scroll-padding-top');
    });
  }

  /** Shows the issues card and moves focus to it, so a keyboard or screen-reader user lands on the list. */
  openIssues(): void {
    this.issuesOpen.set(true);
    afterNextRender(() => {
      const card = this.document.querySelector<HTMLElement>('#rv2-issues .issues');
      card?.scrollIntoView({ behavior: 'smooth', block: 'start' });
      card?.focus({ preventScroll: true });
    }, { injector: this.injector });
  }

  closeIssues(): void {
    this.issuesOpen.set(false);
  }

  /** Go to on the issues card: open the check it is about, or bring its section into view. */
  goToIssue(issue: RubricIssue): void {
    if (issue.checkIndex !== undefined) {
      this.checksCard()?.reveal(issue.checkIndex);
    } else {
      this.scrollTo(issue.field === 'checks' ? 'checks' : 'overview');
    }
  }

  /** A checklist item in the side rail was clicked: bring its card into view. */
  scrollTo(target: ReadinessItem['target']): void {
    const id = { overview: 'rv2-overview', checks: 'rv2-checks', dryRun: 'rv2-dry-run' }[target];
    this.document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  /**
   * Test check or Test checks: the dry run screen, in a popup over the editor so nothing in it is lost, trying these
   * checks as they stand with the draft's scoring policy. Nothing is saved.
   * The checks and policy go in the form Save draft would send them (toSaved builds the body, it calls nothing): what
   * passes the test is what would be stored. So a non-numeric type carries no weights, thresholds or credit, an
   * untouched weight under numeric scoring is the 1 shown, and text is trimmed as a save trims it.
   */
  async testChecks(checks: IRubricCheck[]): Promise<void> {
    const draft = this.store.draft();
    // the buttons are off then too; a test is scored with the policy, so it must be valid
    if (!draft || !checks.length || this.store.scoringInvalid()) {
      return;
    }
    const tested = toSaved({ ...draft, checks }, this.store.settings());
    const { RubricDryRunV2Component } = await import('../rubric-dry-run-v2/rubric-dry-run-v2.component');
    this.dialog.open<unknown, CheckTestData>(RubricDryRunV2Component, {
      data: { definition: { ...draft, checks: tested.checks, scoringPolicy: tested.scoringPolicy } }, width: '1280px', maxWidth: '96vw', height: '92vh',
      ariaLabel: RUBRIC_V2_TEXT.dryRun.testTitle(checks.length),
      panelClass: 'app-confirm-dialog-panel', backdropClass: 'app-confirm-dialog-backdrop'
    });
  }

  /** The Dry run button of the side rail: the dry run page of the saved version. */
  openDryRun(): void {
    const version = this.store.version();
    if (version) {
      void this.router.navigate(['/rubrics-v2', version.rubricId, 'versions', version.semver, 'dry-run']);
    }
  }

  /**
   * Import into draft: the popup reads a pasted or uploaded definition, and it replaces what this draft holds, keeping
   * its id and version. Nothing is saved; when the import leaves problems to fix, the issues card opens on them.
   */
  async importIntoDraft(): Promise<void> {
    const draft = this.store.draft();
    if (!draft || this.store.readOnly()) {
      return;
    }
    const imported = await firstValueFrom(openImportDialog(this.dialog, { draft, settings: this.store.settings() }));
    if (!imported) {
      return;
    }
    this.store.importDefinition(imported);
    if (this.store.issues().length) {
      this.openIssues();
    }
    showToast(this.snackBar, RUBRIC_V2_TEXT.import.loaded(draft.semver, keptOwnIds(draft, imported)), 6000);
  }

  private exportFile(format: RubricDefinitionFormat): void {
    const { rubricId, semver } = this.store.version()!;
    this.api.exportDefinition(rubricId, semver, format).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: text => {
        const url = URL.createObjectURL(new Blob([text], { type: format === 'yaml' ? 'application/yaml' : 'application/json' }));
        const link = this.document.createElement('a');
        link.href = url;
        link.download = `${rubricId}-${semver}.${format}`;
        link.click();
        URL.revokeObjectURL(url);
      },
      error: (error: RubricApiError) => this.snackBar.open(this.messages.exportFailed(error.message), this.messages.ok, { duration: 6000 })
    });
  }

  private copyToClipboard(): void {
    const { rubricId, semver } = this.store.version()!;
    this.api.exportDefinition(rubricId, semver, 'json').pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: text => navigator.clipboard.writeText(text).then(
        () => this.snackBar.open(this.messages.copied, undefined, { duration: 2500 }),
        () => this.snackBar.open(this.messages.copyBlocked, this.messages.ok, { duration: 6000 })),
      error: (error: RubricApiError) => this.snackBar.open(this.messages.copyFailed(error.message), this.messages.ok, { duration: 6000 })
    });
  }
}
