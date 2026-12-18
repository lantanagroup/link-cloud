import { DOCUMENT } from '@angular/common';
import { afterNextRender, ChangeDetectionStrategy, Component, computed, DestroyRef, inject, Injector, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';

import { RubricDefinitionFormat } from '../../../interfaces/validation/rubric.interface';
import { RubricApiError } from '../../../services/gateway/validation/rubric.service';
import { newDefinition, RubricIssue } from '../rubric-draft';
import { takeEditorDefinition, takeEditorNotice } from '../rubric-editor/rubric-editor-state';
import { showToast } from '../../core/toast/toast';
import { openRubricHistory } from '../rubric-history-dialog/rubric-history-dialog.component';
import { loadFonts } from '../rubric-list-v2/rubric-list-v2.component';
import { RubricMenuAction } from '../rubric-v2-shared/rubric-v2-actions';
import { RUBRIC_V2_FLAGS } from '../rubric-v2-shared/rubric-v2-flags';
import { RUBRIC_V2_TEXT } from '../rubric-v2-shared/rubric-v2-text.constants';
import { ChecksCardComponent } from './checks-card/checks-card.component';
import { RUBRIC_EDITOR_API } from './data/rubric-editor-api';
import { EditorHeaderComponent } from './editor-header/editor-header.component';
import { IssuesCardComponent } from './issues-card/issues-card.component';
import { openLeaveDialog } from './leave-dialog/leave-dialog.component';
import type { LeaveConfirmable } from './leave.guard';
import { OverviewCardComponent } from './overview-card/overview-card.component';
import { openSaveConflict } from './save-conflict-dialog/save-conflict-dialog.component';
import { SideRailComponent } from './side-rail/side-rail.component';
import { ReadinessItem, RubricEditorStore, SaveOutcome } from './state/rubric-editor.store';
import { isNumericScoring } from './state/scoring';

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
  imports: [RouterLink, EditorHeaderComponent, IssuesCardComponent, OverviewCardComponent, ChecksCardComponent, SideRailComponent],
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
  private readonly destroyRef = inject(DestroyRef);
  protected readonly flags = inject(RUBRIC_V2_FLAGS);

  protected readonly text = RUBRIC_V2_TEXT.page;
  private readonly messages = RUBRIC_V2_TEXT.messages;
  private readonly saveText = RUBRIC_V2_TEXT.save;

  protected readonly headingIsId = computed(() => !this.store.draft()?.title?.trim());
  private readonly issuesOpen = signal(false);
  /** Check forms with edits not yet saved into the draft; the Checks card is there only once a draft has loaded. */
  private readonly unsavedChecks = computed(() => this.checksCard()?.unsavedChecks() ?? 0);
  /** Work that leaving the page would lose. */
  protected readonly hasUnsavedWork = computed(() => this.store.dirty() || this.unsavedChecks() > 0);
  /** The issues card is shown once asked for, and goes away by itself when nothing is left to fix. */
  protected readonly showIssues = computed(() => this.issuesOpen() && !this.store.readOnly() && this.store.issues().length > 0);

  constructor() {
    // the mockup's Figtree and Montserrat, as on the list page (opening the editor straight from a link skips the list)
    loadFonts(this.document);
    inject(ActivatedRoute).paramMap.pipe(takeUntilDestroyed()).subscribe(params => {
      const rubricId = params.get('rubricId');
      if (rubricId) {
        this.store.load(rubricId, params.get('semver') ?? '');
        return;
      }
      // /rubrics-v2/-/new: a copy or an import handed over by the page that sent us here, or a blank rubric
      this.store.loadNew(takeEditorDefinition() ?? newDefinition());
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
        // the V2 compare page comes later; the current one is used until then
        void this.router.navigate(['/rubrics', version.rubricId, 'compare']);
        return;
      case 'history':
        // the list page's "History of changes" popup, starting on this version
        openRubricHistory(this.dialog, this.store.rubric() ?? { rubricId: version.rubricId }, version.semver);
        return;
      default:
        this.notYet();
    }
  }

  /** The title typed in the heading; the Overview card's Title field shows the same draft value. */
  setTitle(title: string): void {
    const draft = this.store.draft();
    if (draft) {
      this.store.setDraft({ ...draft, title });
    }
  }

  /**
   * Save draft. What the service would refuse is caught here first and pointed at, rather than sent; a numeric
   * scoring type is not sent at all, as the service has none yet (it would answer 400).
   * Answers whether the draft ended up saved, for leaving the page after Save changes.
   */
  async saveDraft(force = false): Promise<boolean> {
    const draft = this.store.draft();
    if (!draft || this.store.saving()) {
      return false;
    }
    if (isNumericScoring(draft.scoringPolicy.type)) {
      showToast(this.snackBar, this.saveText.numericNotSaved, 6000);
      this.scrollTo('overview');
      return false;
    }
    const issues = this.store.issues().length;
    const problems = issues + this.store.numericProblems().length;
    if (problems) {
      showToast(this.snackBar, this.saveText.fixFirst(problems), 5000);
      if (issues) {
        this.openIssues();
      } else {
        this.scrollTo('overview');
      }
      return false;
    }
    const isNew = this.store.isNew();
    return this.onSaved(await this.store.save(force), isNew ? draft.id : null);
  }

  /**
   * Answers whether the draft ended up saved. `createdId` is set when the save created the rubric version, which
   * then opens at its own address.
   */
  private onSaved(outcome: SaveOutcome, createdId: string | null): Promise<boolean> | boolean {
    switch (outcome.kind) {
      case 'saved':
        showToast(this.snackBar, this.saveText.saved(outcome.semver));
        if (createdId) {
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
    const name = this.store.draft()?.title?.trim() || version.rubricId;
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
   * Asked by the route guard before leaving. With unsaved work: Save changes leaves once the draft is saved (a
   * conflict or a refusal keeps the user here, with the reason shown), Discard changes leaves, closing stays.
   */
  async canLeave(): Promise<boolean> {
    if (!this.hasUnsavedWork()) {
      return true;
    }
    const canSave = this.store.dirty() && !this.store.saving();
    const choice = await firstValueFrom(openLeaveDialog(this.dialog, { canSave, unsavedChecks: this.unsavedChecks() }));
    if (choice === 'discard') {
      return true;
    }
    return choice === 'save' && this.saveDraft();
  }

  /** With unsaved work, the browser asks before the tab is closed or reloaded (it words the prompt itself). */
  onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedWork()) {
      event.preventDefault();
      // older Chromium and Safari still need returnValue set to show the prompt
      event.returnValue = '';
    }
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

  /** The Dry run button of the side rail: the dry run page of the saved version. */
  openDryRun(): void {
    const version = this.store.version();
    if (version) {
      void this.router.navigate(['/rubrics-v2', version.rubricId, 'versions', version.semver, 'dry-run']);
    }
  }

  /** Publish, New version, Import, Retire and Delete come in a later step. */
  notYet(): void {
    this.snackBar.open(this.messages.notBuiltYet, this.messages.ok, { duration: 4000 });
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
