import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialog, MatDialogConfig, MatDialogRef } from '@angular/material/dialog';
import { map, Observable } from 'rxjs';

import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

/** What the user chose: save the draft and leave, leave without saving, or stay on the page. */
export type LeaveChoice = 'save' | 'discard' | 'stay';

export interface LeaveDialogData {
  /** The draft has changes Save draft would store; false when only check forms hold edits. */
  canSave: boolean;
  /** Check forms whose edits are not in the draft yet, so not part of a save either. */
  unsavedChecks: number;
}

/**
 * Asked before leaving the editor with unsaved work: the mockup's "leave" modal. With changes to save it offers
 * Discard changes and Save changes; with only open check edits, Keep editing and Discard changes.
 * Closing it (Esc, backdrop) is Keep editing.
 */
@Component({
  selector: 'rb-leave-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 class="title" id="leave-title">{{ text.title }}</h2>
    <p class="message">{{ data.canSave ? text.saveOrDiscard : text.finishChecks }}</p>
    @if (data.unsavedChecks) {
      <p class="message note">{{ text.openChecks(data.unsavedChecks) }}</p>
    }
    <div class="actions">
      @if (!data.canSave) {
        <button type="button" class="btn primary keep" (click)="ref.close('stay')">{{ text.keepEditing }}</button>
      }
      <button type="button" class="btn ghost discard" (click)="ref.close('discard')">
        <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 6h18M8 6V4h8v2M19 6l-1 14H6L5 6"/></svg>
        {{ text.discard }}
      </button>
      @if (data.canSave) {
        <button type="button" class="btn primary save" (click)="ref.close('save')">
          <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M5 12l5 5L20 7"/></svg>
          {{ text.save }}
        </button>
      }
    </div>
  `,
  // the shared popup look (title, message, buttons, ghost Discard); only the open-checks note is this dialog's
  styleUrl: '../editor-dialog.scss',
  styles: [`.note { margin-top: -6px; color: #8a6500; }`]
})
export class LeaveDialogComponent {
  protected readonly data = inject<LeaveDialogData>(MAT_DIALOG_DATA);
  protected readonly ref = inject<MatDialogRef<LeaveDialogComponent, LeaveChoice>>(MatDialogRef);
  protected readonly text = RUBRIC_V2_TEXT.leave;
}

/** Opens the leave dialog; dismissing it counts as staying. Focus starts on the safe choice to keep the work. */
export function openLeaveDialog(dialog: MatDialog, data: LeaveDialogData): Observable<LeaveChoice> {
  const config: MatDialogConfig<LeaveDialogData> = {
    data, width: '460px', maxWidth: '92vw', autoFocus: data.canSave ? '.save' : '.keep', ariaLabelledBy: 'leave-title',
    panelClass: 'app-confirm-dialog-panel', backdropClass: 'app-confirm-dialog-backdrop'
  };
  return dialog.open(LeaveDialogComponent, config).afterClosed().pipe(map(choice => choice ?? 'stay'));
}
