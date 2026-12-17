import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialog, MatDialogConfig, MatDialogRef } from '@angular/material/dialog';
import { map, Observable } from 'rxjs';

import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

/** What the user chose: drop their edits and load the saved draft, replace it with theirs, or neither. */
export type SaveConflictChoice = 'reload' | 'overwrite' | 'cancel';

export interface SaveConflictData {
  /** The rubric's title, or its id when it has none. */
  name: string;
  semver: string;
}

/**
 * Shown when Save draft is refused because someone saved the draft after it was opened (HTTP 412).
 * The mockup's "saveConflict" modal: Cancel, Reload their version, Save mine anyway.
 */
@Component({
  selector: 'rb-save-conflict-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="head">
      <span class="icon" aria-hidden="true">
        <svg width="20" height="20" viewBox="0 0 24 24" fill="none">
          <path d="M12 4 2.8 19.5h18.4L12 4Z" stroke="currentColor" stroke-width="2" stroke-linejoin="round"/>
          <path d="M12 10v4.2" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>
          <circle cx="12" cy="16.9" r="1.1" fill="currentColor"/>
        </svg>
      </span>
      <h2 class="title" id="save-conflict-title">{{ text.conflictTitle }}</h2>
    </div>
    <p class="message">{{ text.conflictBefore }} <b>{{ data.name }} v{{ data.semver }}</b> {{ text.conflictAfter }}</p>
    <ul class="options">
      <li><b>{{ text.reloadTheirs }}</b> {{ text.reloadTheirsHint }}</li>
      <li><b>{{ text.saveMine }}</b> {{ text.saveMineHint }}</li>
    </ul>
    <div class="actions">
      <button type="button" class="btn" (click)="ref.close('cancel')">{{ text.cancel }}</button>
      <button type="button" class="btn reload" (click)="ref.close('reload')">{{ text.reloadTheirs }}</button>
      <button type="button" class="btn primary overwrite" (click)="ref.close('overwrite')">{{ text.saveMine }}</button>
    </div>
  `,
  // the confirm dialog's look (core/confirm-dialog), with the mockup's .conflict-head and .conflict-opts
  styles: [`
    :host { display: block; padding: 26px 27px; font-family: Figtree, -apple-system, "Segoe UI", sans-serif; color: #0d0d12; }
    .head { display: flex; align-items: center; gap: 12px; margin-bottom: 6px; }
    .icon { flex: none; width: 36px; height: 36px; border-radius: 10px; background: #fff1ea; color: #b4521c;
      display: inline-flex; align-items: center; justify-content: center; }
    .title { margin: 0; font-family: Montserrat, sans-serif; font-size: 17px; font-weight: 600; line-height: 1.5; }
    .message { margin: 0; font-size: 14px; line-height: 1.5; color: #6b6e85; overflow-wrap: anywhere; }
    .message b { font-weight: 700; color: #0d0d12; }
    .options { margin: 12px 0 18px; padding-left: 20px; font-size: 15px; line-height: 1.5; color: #2a2c3a; }
    .options li + li { margin-top: 4px; }
    .options b { color: #0d0d12; }
    .actions { display: flex; justify-content: flex-end; gap: 8px; flex-wrap: wrap; }
    .btn {
      display: inline-flex; align-items: center; height: 32px; padding: 0 12px; border: 1px solid #c9cad6; border-radius: 8px;
      background: #fff; color: #0d0d12; font: 600 13.5px Figtree, -apple-system, "Segoe UI", sans-serif; cursor: pointer;
      transition: background-color .12s, border-color .12s;
      &:hover { border-color: #2a2c3a; }
      &:focus-visible { outline: 2px solid #5b8fc7; outline-offset: 2px; }
    }
    .primary { background: #0b5394; border-color: #0b5394; color: #fff; }
    .primary:hover { background: #064173; border-color: #064173; }
  `]
})
export class SaveConflictDialogComponent {
  protected readonly data = inject<SaveConflictData>(MAT_DIALOG_DATA);
  protected readonly ref = inject<MatDialogRef<SaveConflictDialogComponent, SaveConflictChoice>>(MatDialogRef);
  protected readonly text = RUBRIC_V2_TEXT.save;
}

/** Opens the conflict dialog; dismissing it (Esc, backdrop) counts as Cancel. */
export function openSaveConflict(dialog: MatDialog, data: SaveConflictData): Observable<SaveConflictChoice> {
  const config: MatDialogConfig<SaveConflictData> = {
    data, width: '520px', maxWidth: '92vw', autoFocus: '.overwrite', ariaLabelledBy: 'save-conflict-title',
    panelClass: 'app-confirm-dialog-panel', backdropClass: 'app-confirm-dialog-backdrop'
  };
  return dialog.open(SaveConflictDialogComponent, config).afterClosed().pipe(map(choice => choice ?? 'cancel'));
}
