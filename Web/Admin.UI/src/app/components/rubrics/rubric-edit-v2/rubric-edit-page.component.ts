import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';

import { RubricDefinitionFormat } from '../../../interfaces/validation/rubric.interface';
import { RubricApiError } from '../../../services/gateway/validation/rubric.service';
import { showToast } from '../../core/toast/toast';
import { loadFonts } from '../rubric-list-v2/rubric-list-v2.component';
import { RubricMenuAction } from '../rubric-v2-shared/rubric-v2-actions';
import { RUBRIC_V2_FLAGS } from '../rubric-v2-shared/rubric-v2-flags';
import { RUBRIC_V2_TEXT } from '../rubric-v2-shared/rubric-v2-text.constants';
import { ChecksCardComponent } from './checks-card/checks-card.component';
import { RUBRIC_EDITOR_API } from './data/rubric-editor-api';
import { EditorHeaderComponent } from './editor-header/editor-header.component';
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
 * presentational children emit. Route: /rubrics-v2/:rubricId/versions/:semver
 */
@Component({
  selector: 'app-rubric-edit-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, EditorHeaderComponent, OverviewCardComponent, ChecksCardComponent, SideRailComponent],
  providers: [RubricEditorStore],
  templateUrl: './rubric-edit-page.component.html',
  styleUrl: './rubric-edit-page.component.scss'
})
export class RubricEditPageComponent {
  protected readonly store = inject(RubricEditorStore);
  private readonly api = inject(RUBRIC_EDITOR_API);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly flags = inject(RUBRIC_V2_FLAGS);

  protected readonly text = RUBRIC_V2_TEXT.page;
  private readonly messages = RUBRIC_V2_TEXT.messages;
  private readonly saveText = RUBRIC_V2_TEXT.save;

  protected readonly headingIsId = computed(() => !this.store.draft()?.title?.trim());

  constructor() {
    // the mockup's Figtree and Montserrat, as on the list page (opening the editor straight from a link skips the list)
    loadFonts(inject(DOCUMENT));
    inject(ActivatedRoute).paramMap.pipe(takeUntilDestroyed()).subscribe(params =>
      this.store.load(params.get('rubricId') ?? '', params.get('semver') ?? ''));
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
        // the V2 history dialog needs the history API (step 5); the rubric page lists its events until then
        void this.router.navigate(['/rubrics', version.rubricId]);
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
   */
  async saveDraft(force = false): Promise<void> {
    const draft = this.store.draft();
    if (!draft || this.store.saving()) {
      return;
    }
    if (isNumericScoring(draft.scoringPolicy.type)) {
      showToast(this.snackBar, this.saveText.numericNotSaved, 6000);
      this.scrollTo('overview');
      return;
    }
    const issues = this.store.issues();
    const problems = issues.length + this.store.numericProblems().length;
    if (problems) {
      showToast(this.snackBar, this.saveText.fixFirst(problems), 5000);
      this.scrollTo(issues.length && issues.every(issue => issue.checkIndex !== undefined) ? 'checks' : 'overview');
      return;
    }
    this.onSaved(await this.store.save(force));
  }

  private onSaved(outcome: SaveOutcome): void {
    switch (outcome.kind) {
      case 'saved':
        showToast(this.snackBar, this.saveText.saved(outcome.semver));
        return;
      case 'conflict':
        this.resolveConflict();
        return;
      case 'locked':
        showToast(this.snackBar, this.saveText.locked, 6000);
        this.store.reload();
        return;
      case 'invalid':
        showToast(this.snackBar, [this.saveText.invalid, ...(outcome.errors.length ? outcome.errors.slice(0, 3) : [outcome.message])].join(' '), 8000);
        return;
      case 'failed':
        showToast(this.snackBar, this.saveText.failed(outcome.message), 6000);
    }
  }

  /** Someone saved the draft after it was opened: reload theirs, replace it with ours, or leave both as they are. */
  private resolveConflict(): void {
    const version = this.store.version()!;
    const name = this.store.draft()?.title?.trim() || version.rubricId;
    openSaveConflict(this.dialog, { name, semver: version.semver }).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(choice => {
      if (choice === 'overwrite') {
        void this.saveDraft(true);
      } else if (choice === 'reload') {
        this.store.reload();
        showToast(this.snackBar, this.saveText.reloaded);
      }
    });
  }

  /** A checklist item in the side rail was clicked: bring its card into view. */
  scrollTo(target: ReadinessItem['target']): void {
    const id = { overview: 'rv2-overview', checks: 'rv2-checks', dryRun: 'rv2-dry-run' }[target];
    document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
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
        const link = document.createElement('a');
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
