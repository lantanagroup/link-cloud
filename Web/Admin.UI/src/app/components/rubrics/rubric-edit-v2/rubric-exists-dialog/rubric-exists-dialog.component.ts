import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialog, MatDialogConfig, MatDialogRef } from '@angular/material/dialog';
import { map, Observable } from 'rxjs';

import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

/**
 * Start a new version of the existing rubric, or go on with a new rubric under another id. Closing the popup
 * (Esc, clicking outside) counts as going on with a new rubric: the taken id can't be kept either way.
 */
export type RubricExistsChoice = 'new-version' | 'continue';

export interface RubricExistsData {
  /** The id typed for the new rubric, which an existing rubric already has. */
  id: string;
}

/**
 * Shown on the new rubric page when the id typed is already a rubric's (checked with the service as the id or
 * version field is left), since a new rubric can't reuse it: Continue with a new rubric, or Create new version.
 */
@Component({
  selector: 'rb-rubric-exists-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 class="title" id="rubric-exists-title">{{ text.title }}</h2>
    <p class="message">{{ text.message.before }}<strong class="rubric-id">{{ data.id }}</strong>{{ text.message.after }}</p>
    <p class="message">{{ text.newVersionHint }}</p>
    <div class="actions">
      <button type="button" class="btn continue" (click)="ref.close('continue')">{{ text.continue }}</button>
      <button type="button" class="btn primary new-version" (click)="ref.close('new-version')">{{ text.newVersion }}</button>
    </div>
  `,
  styleUrl: '../editor-dialog.scss'
})
export class RubricExistsDialogComponent {
  protected readonly data = inject<RubricExistsData>(MAT_DIALOG_DATA);
  protected readonly ref = inject<MatDialogRef<RubricExistsDialogComponent, RubricExistsChoice>>(MatDialogRef);
  protected readonly text = RUBRIC_V2_TEXT.rubricExists;
}

/** Opens the dialog; closing it (Esc, backdrop) answers 'continue'. Focus starts on the choice that keeps the work. */
export function openRubricExists(dialog: MatDialog, data: RubricExistsData): Observable<RubricExistsChoice> {
  const config: MatDialogConfig<RubricExistsData> = {
    data, width: '480px', maxWidth: '92vw', autoFocus: '.continue', ariaLabelledBy: 'rubric-exists-title',
    panelClass: 'app-confirm-dialog-panel', backdropClass: 'app-confirm-dialog-backdrop'
  };
  return dialog.open(RubricExistsDialogComponent, config).afterClosed().pipe(map(choice => choice ?? 'continue'));
}
