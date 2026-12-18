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
  // the confirm dialog's look (core/confirm-dialog), with the mockup's ghost Discard and icon buttons
  styles: [`
    :host { display: block; padding: 26px 27px; font-family: Figtree, -apple-system, "Segoe UI", sans-serif; color: #0d0d12; }
    .title { margin: 0 0 4px; font-family: Montserrat, sans-serif; font-size: 17px; font-weight: 600; line-height: 1.5; }
    .message { margin: 0 0 14px; font-size: 14px; line-height: 1.5; color: #6b6e85; }
    .note { margin-top: -6px; color: #8a6500; }
    .actions { display: flex; justify-content: flex-end; gap: 8px; flex-wrap: wrap; }
    .btn {
      display: inline-flex; align-items: center; gap: 6px; height: 32px; padding: 0 12px; border: 1px solid #c9cad6; border-radius: 8px;
      background: #fff; color: #0d0d12; font: 600 13.5px Figtree, -apple-system, "Segoe UI", sans-serif; cursor: pointer;
      transition: background-color .12s, border-color .12s, color .12s;
      &:hover { border-color: #2a2c3a; }
      &:focus-visible { outline: 2px solid #5b8fc7; outline-offset: 2px; }
    }
    .ghost { border-color: transparent; background: transparent; color: #6b6e85; }
    .ghost:hover { border-color: transparent; background: #f0f0f7; color: #b8566a; }
    .primary { background: #0b5394; border-color: #0b5394; color: #fff; }
    .primary:hover { background: #064173; border-color: #064173; }
  `]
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
