import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialog, MatDialogConfig, MatDialogRef } from '@angular/material/dialog';
import { Observable, map } from 'rxjs';

/** What the confirm dialog says. `subject` is shown in bold before the message: "<b>name</b> will be removed…". */
export interface ConfirmDialogData {
  title: string;
  message: string;
  subject?: string;
  confirmText: string;
  cancelText?: string;
  /** `danger` paints the confirm button red, for something that removes. */
  tone?: 'danger' | 'primary';
}

/**
 * A small yes/no dialog: a title, a sentence, Cancel and a confirm button. Closes with true when confirmed.
 * Open it with `openConfirm(dialog, data)`, which answers true or false.
 */
@Component({
  selector: 'app-confirm-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 class="title" id="confirm-title">{{ data.title }}</h2>
    <p class="message">@if (data.subject) {<b>{{ data.subject }}</b>{{ ' ' }}}{{ data.message }}</p>
    <div class="actions">
      <button type="button" class="btn" (click)="ref.close(false)">{{ data.cancelText ?? 'Cancel' }}</button>
      <button type="button" class="btn confirm" [class.danger]="data.tone !== 'primary'" (click)="ref.close(true)">{{ data.confirmText }}</button>
    </div>
  `,
  // the V2 mockup's .modal: 17px title, a grey sentence, small buttons
  styles: [`
    :host { display: block; padding: 26px 27px; font-family: Figtree, -apple-system, "Segoe UI", sans-serif; color: #0d0d12; }
    .title { margin: 0 0 4px; font-family: Montserrat, sans-serif; font-size: 17px; font-weight: 600; line-height: 1.5; color: #0d0d12; }
    .message { margin: 0 0 14px; font-size: 14px; line-height: 1.5; color: #6b6e85; overflow-wrap: anywhere; }
    .message b { font-weight: 700; }
    .actions { display: flex; justify-content: flex-end; gap: 8px; }
    .btn {
      display: inline-flex; align-items: center; height: 32px; padding: 0 12px; border: 1px solid #c9cad6; border-radius: 8px;
      background: #fff; color: #0d0d12; font: 600 13.5px Figtree, -apple-system, "Segoe UI", sans-serif; cursor: pointer; transition: background-color .12s, border-color .12s;
      &:hover { border-color: #2a2c3a; }
      &:focus-visible { outline: 2px solid #5b8fc7; outline-offset: 2px; }
    }
    .confirm { background: #0b5394; border-color: #0b5394; color: #fff; }
    .confirm:hover { background: #064173; border-color: #064173; }
    .confirm.danger { background: #b8566a; border-color: #b8566a; }
    .confirm.danger:hover { background: #a94a5e; border-color: #a94a5e; }
  `]
})
export class ConfirmDialogComponent {
  protected readonly data = inject<ConfirmDialogData>(MAT_DIALOG_DATA);
  protected readonly ref = inject<MatDialogRef<ConfirmDialogComponent, boolean>>(MatDialogRef);
}

/** Opens the confirm dialog; emits true when confirmed, false when cancelled or dismissed. */
export function openConfirm(dialog: MatDialog, data: ConfirmDialogData): Observable<boolean> {
  const config: MatDialogConfig<ConfirmDialogData> = {
    data, width: '480px', maxWidth: '92vw', autoFocus: 'dialog', ariaLabelledBy: 'confirm-title',
    panelClass: 'app-confirm-dialog-panel', backdropClass: 'app-confirm-dialog-backdrop'
  };
  return dialog.open(ConfirmDialogComponent, config).afterClosed().pipe(map(result => result === true));
}
