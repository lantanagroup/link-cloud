import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MAT_DIALOG_DATA, MatDialog, MatDialogConfig, MatDialogRef } from '@angular/material/dialog';
import { Observable } from 'rxjs';

import { IRubricDefinition, IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import { RubricApiError } from '../../../../services/gateway/validation/rubric.service';
import { TextFileInputComponent } from '../../../core/text-file-input/text-file-input.component';
import { RubricIssue } from '../../rubric-draft';
import { DEFINITION_FILE_TYPES, definitionFormat, SAMPLE_DEFINITION_TEXT } from '../../rubric-v2-shared/definition-file';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { RUBRIC_EDITOR_API } from '../data/rubric-editor-api';
import { importProblems, intoDraft, readErrors } from '../state/import';

export interface ImportDialogData {
  /** The open draft: its id and version stay, the rest is replaced. */
  draft: IRubricDefinition;
  settings: IRubricSettings | null;
}

/** The import problems listed; the rest are counted ("…and 4 more"), as in the mockup. */
const PROBLEMS_SHOWN = 8;

/**
 * Import into draft (V8 mockup's importDraft modal): paste, upload or drop a YAML or JSON definition. The service
 * reads it ($validate, which saves nothing). When it would leave problems to fix, they are listed and the button
 * becomes Load anyway. Answers the imported definition, or undefined for Cancel; the page puts it into the draft.
 */
@Component({
  selector: 'rb-import-dialog',
  imports: [TextFileInputComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 class="title" id="import-title">{{ title }}</h2>
    <p class="message">{{ text.replaces }}</p>

    <app-text-file-input inputId="import-text" hideLabel [label]="text.label" [placeholder]="text.placeholder"
                         [accept]="fileTypes" [sample]="sample" [texts]="boxText" [error]="error()"
                         [value]="body()" (valueChange)="setBody($event)" [(fileName)]="fileName" />

    @if (problems(); as list) {
      <div class="problems" role="status">
        <b>{{ problemsHeading() }}</b>
        <ul>
          @for (problem of shownProblems(); track problem) {
            <li><span class="where">{{ problem.path }}</span> <span>{{ problem.message }}</span></li>
          }
        </ul>
        @if (moreProblems(); as more) { <p class="note">{{ more }}</p> }
        <p class="note">{{ text.problemsNote }}</p>
      </div>
    }

    <div class="actions">
      <button type="button" class="btn cancel" (click)="ref.close()">{{ text.cancel }}</button>
      <button type="button" class="btn primary" [disabled]="reading()" (click)="load()">
        {{ reading() ? text.reading : problems() ? text.loadAnyway : text.load }}
      </button>
    </div>
  `,
  styleUrls: ['../editor-dialog.scss', './import-dialog.component.scss']
})
export class ImportDialogComponent {
  protected readonly data = inject<ImportDialogData>(MAT_DIALOG_DATA);
  protected readonly ref = inject<MatDialogRef<ImportDialogComponent, IRubricDefinition>>(MatDialogRef);
  private readonly api = inject(RUBRIC_EDITOR_API);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly text = RUBRIC_V2_TEXT.import;
  protected readonly fileTypes = DEFINITION_FILE_TYPES;
  protected readonly boxText = RUBRIC_V2_TEXT.definitionBox;
  protected readonly sample = SAMPLE_DEFINITION_TEXT;
  protected readonly title = this.text.title(this.data.draft.semver);

  protected readonly body = signal('');
  /** The file the text came from, which says whether it is YAML or JSON. */
  protected readonly fileName = signal<string | null>(null);
  protected readonly reading = signal(false);
  protected readonly error = signal<string | null>(null);
  /** What loading it would leave to fix, with the definition they are about; cleared when the text changes. */
  protected readonly problems = signal<RubricIssue[] | null>(null);
  protected readonly shownProblems = computed(() => this.problems()?.slice(0, PROBLEMS_SHOWN) ?? []);
  protected readonly problemsHeading = computed(() => this.text.problems(this.problems()?.length ?? 0));
  protected readonly moreProblems = computed(() => {
    const hidden = (this.problems()?.length ?? 0) - PROBLEMS_SHOWN;
    return hidden > 0 ? this.text.more(hidden) : null;
  });
  private checked: IRubricDefinition | null = null;

  protected setBody(value: string): void {
    this.body.set(value);
    this.error.set(null);
    this.problems.set(null);
    this.checked = null;
  }

  /**
   * First press: the service reads the text; a definition with nothing to fix is loaded straight away, otherwise
   * its problems are listed. Second press (Load anyway), with the text unchanged: loaded as it is.
   */
  protected load(): void {
    if (this.checked) {
      this.ref.close(this.checked);
      return;
    }
    const body = this.body().trim();
    if (!body) {
      this.error.set(this.text.empty);
      return;
    }
    this.busy(true);
    this.error.set(null);
    this.api.readDefinition(body, definitionFormat(body, this.fileName()))
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          this.busy(false);
          if (this.body().trim() !== body) {
            return;  // typed over while it was being read: the answer is about text no longer there
          }
          const definition = result.definition;
          if (!definition || typeof definition !== 'object' || Array.isArray(definition)) {
            this.error.set(result.errors.length ? this.text.failed(readErrors(result.errors)) : this.text.notADefinition);
            return;
          }
          const problems = importProblems(intoDraft(this.data.draft, definition), this.data.settings, result.valid ? [] : result.errors);
          if (!problems.length) {
            this.ref.close(definition);
            return;
          }
          this.checked = definition;
          this.problems.set(problems);
        },
        error: (error: RubricApiError) => {
          this.busy(false);
          this.error.set(this.text.failed(error.message));
        }
      });
  }

  /** While the service reads it the popup stays open: Escape or a backdrop click would drop the answer. */
  private busy(reading: boolean): void {
    this.reading.set(reading);
    this.ref.disableClose = reading;
  }
}

/** Opens Import into draft; answers the imported definition, or undefined when cancelled. */
export function openImportDialog(dialog: MatDialog, data: ImportDialogData): Observable<IRubricDefinition | undefined> {
  const config: MatDialogConfig<ImportDialogData> = {
    data, width: '640px', maxWidth: '92vw', autoFocus: '#import-text', ariaLabelledBy: 'import-title',
    panelClass: 'app-confirm-dialog-panel', backdropClass: 'app-confirm-dialog-backdrop'
  };
  return dialog.open(ImportDialogComponent, config).afterClosed();
}
