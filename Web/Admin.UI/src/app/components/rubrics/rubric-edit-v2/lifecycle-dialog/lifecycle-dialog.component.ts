import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialog, MatDialogConfig, MatDialogRef } from '@angular/material/dialog';
import { map, Observable } from 'rxjs';

import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

export interface LifecycleDialogData {
  /** "Publish v1.2.0?", "Retire v1.2.0?", "Delete draft v1.2.0?" */
  title: string;
  /** What it does, as the mockup words it. */
  message: string;
  /** What to know before going ahead (planAction's warnings, unsaved changes); none of them stops it. */
  warnings: string[];
  /** The word on the button that does it. */
  confirm: string;
  /** What must be typed before the button works (the rubric id, when planAction asks for it); none when absent. */
  typeToConfirm?: string | null;
}

/**
 * The confirmation before publishing, retiring or deleting a version: the mockup's confirmPublish, confirmRetire and
 * confirmDelete modals, which differ only in their words. None of these can be undone, so focus starts on Cancel and
 * Enter alone does nothing harmful. Answers true for the confirm button; Cancel, Esc and the backdrop answer false.
 */
@Component({
  selector: 'rb-lifecycle-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 class="title" id="lifecycle-title">{{ data.title }}</h2>
    <p class="message">{{ data.message }}</p>
    @for (warning of data.warnings; track warning) {
      <p class="message warning" role="note">{{ warning }}</p>
    }
    @if (data.typeToConfirm; as expected) {
      <div class="field">
        <label for="lc-confirm">{{ text.typeToConfirm(expected) }}</label>
        <input id="lc-confirm" class="input" autocomplete="off" spellcheck="false"
               [value]="typed()" (input)="typed.set($any($event.target).value)" />
      </div>
    }
    <div class="actions">
      <button type="button" class="btn cancel" (click)="ref.close(false)">{{ text.cancel }}</button>
      <button type="button" class="btn primary confirm" [disabled]="!confirmed()" (click)="ref.close(true)">{{ data.confirm }}</button>
    </div>
  `,
  // the shared popup look; only the warning colour is this popup's
  styleUrl: '../editor-dialog.scss',
  styles: [`.warning { color: #8a6500; }`]
})
export class LifecycleDialogComponent {
  protected readonly data = inject<LifecycleDialogData>(MAT_DIALOG_DATA);
  protected readonly ref = inject<MatDialogRef<LifecycleDialogComponent, boolean>>(MatDialogRef);
  protected readonly text = RUBRIC_V2_TEXT.lifecycle;
  protected readonly typed = signal('');
  protected readonly confirmed = computed(() => !this.data.typeToConfirm || this.typed().trim() === this.data.typeToConfirm);
}

/** Opens the confirmation; anything but the confirm button answers false. */
export function openLifecycleDialog(dialog: MatDialog, data: LifecycleDialogData): Observable<boolean> {
  const config: MatDialogConfig<LifecycleDialogData> = {
    data, width: '480px', maxWidth: '92vw', autoFocus: data.typeToConfirm ? '#lc-confirm' : '.cancel',
    ariaLabelledBy: 'lifecycle-title', panelClass: 'app-confirm-dialog-panel', backdropClass: 'app-confirm-dialog-backdrop'
  };
  return dialog.open(LifecycleDialogComponent, config).afterClosed().pipe(map(choice => choice === true));
}
