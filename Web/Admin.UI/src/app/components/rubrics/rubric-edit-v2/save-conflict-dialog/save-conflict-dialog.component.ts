import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialog, MatDialogConfig, MatDialogRef } from '@angular/material/dialog';
import { map, Observable } from 'rxjs';

import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

/** What the user chose: drop their edits and load the saved draft, replace it with theirs, or neither. */
export type SaveConflictChoice = 'reload' | 'overwrite' | 'cancel';

export interface SaveConflictData {
  /** The rubric's description, or its id when it has none. */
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
  // the shared popup look, plus the mockup's .conflict-head (warning icon beside the title) and .conflict-opts
  styleUrl: '../editor-dialog.scss',
  styles: [`
    .head { display: flex; align-items: center; gap: 12px; margin-bottom: 6px; }
    .head .title { margin: 0; }
    .icon { flex: none; width: 36px; height: 36px; border-radius: 10px; background: #fff1ea; color: #b4521c;
      display: inline-flex; align-items: center; justify-content: center; }
    .message { margin: 0; }
    .options { margin: 12px 0 18px; padding-left: 20px; font-size: 15px; line-height: 1.5; color: #2a2c3a; }
    .options li + li { margin-top: 4px; }
    .options b { color: #0d0d12; }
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
