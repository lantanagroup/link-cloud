import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialog, MatDialogConfig, MatDialogRef } from '@angular/material/dialog';
import { firstValueFrom, Observable } from 'rxjs';

import { IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import { RubricApiError } from '../../../../services/gateway/validation/rubric.service';
import { semverProblem } from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { RUBRIC_EDITOR_API } from '../data/rubric-editor-api';
import { toDraft, toSaved } from '../state/scoring';

export interface NewVersionData {
  rubricId: string;
  /** The rubric's description, or its id when it has none. */
  name: string;
  /** The version copied. */
  fromSemver: string;
  /** Offered in the box: the next free version. */
  suggestedSemver: string;
  /** The service's settings, for the version number's length limit. */
  settings?: IRubricSettings | null;
}

/**
 * The mockup's "New version" modal: a version number (offered as the next free one), checked with the service
 * ($validate-id-semver) when the box is left or Enter is pressed. Create draft registers a draft copy of
 * `fromSemver` under it and closes with the new version; Cancel or Esc closes with nothing.
 */
@Component({
  selector: 'rb-new-version-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 class="title" id="new-version-title">{{ text.title(data.name) }}</h2>
    <p class="message">{{ text.from(data.fromSemver) }}</p>
    <div class="field">
      <label for="nv-semver">{{ text.label }} <span class="req" aria-hidden="true">*</span></label>
      <input id="nv-semver" class="input" maxlength="32" autocomplete="off" spellcheck="false" placeholder="1.3.0"
             [value]="semver()" [class.invalid]="!!error()" [attr.aria-invalid]="!!error()"
             [attr.aria-describedby]="error() ? 'nv-error' : 'nv-hint'"
             (input)="setSemver($any($event.target).value)" (blur)="check()" (keydown.enter)="create()">
      @if (error(); as error) {
        <p class="error" id="nv-error" role="alert">{{ error }}</p>
      } @else {
        <p class="hint" id="nv-hint">{{ text.hint }}</p>
      }
    </div>
    <div class="actions">
      <button type="button" class="btn" [disabled]="busy()" (click)="ref.close()">{{ text.cancel }}</button>
      <button type="button" class="btn primary create" [disabled]="busy()" (click)="create()">{{ text.create }}</button>
    </div>
  `,
  styleUrl: '../editor-dialog.scss'
})
export class NewVersionDialogComponent {
  protected readonly data = inject<NewVersionData>(MAT_DIALOG_DATA);
  protected readonly ref = inject<MatDialogRef<NewVersionDialogComponent, string>>(MatDialogRef);
  private readonly api = inject(RUBRIC_EDITOR_API);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly text = RUBRIC_V2_TEXT.newVersion;

  protected readonly semver = signal(this.data.suggestedSemver);
  protected readonly error = signal<string | null>(null);
  /** Creating the draft: the buttons wait, and Esc can't close the dialog halfway. */
  protected readonly busy = signal(false);
  /** The version the service last said is free, so Create draft does not ask again for the same one. */
  private freeSemver: string | null = null;
  /** The check under way, if any. */
  private checking: { semver: string; answer: Promise<boolean> } | null = null;
  private destroyed = false;

  constructor() {
    this.destroyRef.onDestroy(() => this.destroyed = true);
  }

  protected setSemver(value: string): void {
    this.semver.set(value);
    this.error.set(null);
  }

  /** Answers whether the version in the box is well formed and free; says why not under the box. */
  protected check(): Promise<boolean> {
    const semver = this.semver().trim();
    // the editor's own rules first (empty, format, leading zeros): the service would strip leading zeros
    const problem = semverProblem(semver, this.data.settings);
    if (problem) {
      this.error.set(problem);
      return Promise.resolve(false);
    }
    if (semver === this.freeSemver) {
      return Promise.resolve(true);
    }
    // leaving the box to click Create draft checks first: Create draft waits for that answer instead of asking again
    if (this.checking?.semver !== semver) {
      this.checking = { semver, answer: this.ask(semver) };
    }
    return this.checking.answer;
  }

  private async ask(semver: string): Promise<boolean> {
    try {
      const answer = await firstValueFrom(this.api.checkIdAndSemver(this.data.rubricId, semver));
      // typed on while the answer was coming: that answer is about an older value
      if (this.destroyed || semver !== this.semver().trim()) {
        return false;
      }
      if (!answer.semver.valid) {
        this.error.set(this.text.invalid);
        return false;
      }
      if (answer.semver.exists) {
        this.error.set(this.text.taken(semver, answer.semver.existingStatus));
        return false;
      }
      this.freeSemver = semver;
      return true;
    } catch (error) {
      if (!this.destroyed) {
        this.error.set(this.text.checkFailed(reasonOf(error)));
      }
      return false;
    } finally {
      if (this.checking?.semver === semver) {
        this.checking = null;
      }
    }
  }

  protected async create(): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.ref.disableClose = true;
    try {
      if (!await this.check()) {
        return;
      }
      const semver = this.semver().trim();
      const source = await firstValueFrom(this.api.getVersion(this.data.rubricId, this.data.fromSemver));
      if (!source.definition) {
        throw new Error(this.text.noDefinition(this.data.fromSemver));
      }
      const copy = toSaved({ ...toDraft(source.definition, this.data.settings), semver }, this.data.settings);
      await firstValueFrom(this.api.saveDraft(copy, null, true));
      this.ref.close(semver);
    } catch (error) {
      if (!this.destroyed) {
        const semver = this.semver().trim();
        // 412: someone registered this version since it was checked
        this.error.set(error instanceof RubricApiError && error.status === 412
          ? this.text.taken(semver) : this.text.failed(reasonOf(error)));
        this.freeSemver = null;
      }
    } finally {
      this.busy.set(false);
      this.ref.disableClose = false;
    }
  }
}

/** The reason to show for a failed request: RubricApiError words it for people. */
function reasonOf(error: unknown): string {
  return error instanceof Error && error.message ? error.message : 'the service did not answer';
}

/** Opens the dialog; answers the version created, or undefined when it was closed without creating one. */
export function openNewVersion(dialog: MatDialog, data: NewVersionData): Observable<string | undefined> {
  const config: MatDialogConfig<NewVersionData> = {
    data, width: '460px', maxWidth: '92vw', autoFocus: '#nv-semver', ariaLabelledBy: 'new-version-title',
    panelClass: 'app-confirm-dialog-panel', backdropClass: 'app-confirm-dialog-backdrop'
  };
  return dialog.open(NewVersionDialogComponent, config).afterClosed();
}
