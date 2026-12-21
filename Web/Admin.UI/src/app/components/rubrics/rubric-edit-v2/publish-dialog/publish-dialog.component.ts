import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialog, MatDialogConfig, MatDialogRef } from '@angular/material/dialog';
import { map, Observable } from 'rxjs';

import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

export interface PublishDialogData {
  semver: string;
  /** What to know before going ahead (planAction's warnings); none of them stops it. */
  warnings: string[];
}

/**
 * Asked before a draft is published: the mockup's "confirmPublish" modal, plus anything to know first (warnings). Answers true for Publish; Cancel, Esc and the backdrop answer false.
 */
@Component({
  selector: 'rb-publish-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 class="title" id="publish-title">{{ text.title(data.semver) }}</h2>
    <p class="message">{{ text.locks }}</p>
    @for (warning of data.warnings; track warning) {
      <p class="message warning" role="note">{{ warning }}</p>
    }
    <div class="actions">
      <button type="button" class="btn cancel" (click)="ref.close(false)">{{ text.cancel }}</button>
      <button type="button" class="btn primary confirm" (click)="ref.close(true)">{{ text.confirm }}</button>
    </div>
  `,
  // the shared popup look; only the warning colour is this popup's
  styleUrl: '../editor-dialog.scss',
  styles: [`.warning { color: #8a6500; }`]
})
export class PublishDialogComponent {
  protected readonly data = inject<PublishDialogData>(MAT_DIALOG_DATA);
  protected readonly ref = inject<MatDialogRef<PublishDialogComponent, boolean>>(MatDialogRef);
  protected readonly text = RUBRIC_V2_TEXT.publish;
}

/**
 * Opens the publish confirmation; anything but Publish answers false. Publishing can't be undone, so focus starts
 * on Cancel and Enter alone doesn't publish.
 */
export function openPublishDialog(dialog: MatDialog, data: PublishDialogData): Observable<boolean> {
  const config: MatDialogConfig<PublishDialogData> = {
    data, width: '480px', maxWidth: '92vw', autoFocus: '.cancel', ariaLabelledBy: 'publish-title',
    panelClass: 'app-confirm-dialog-panel', backdropClass: 'app-confirm-dialog-backdrop'
  };
  return dialog.open(PublishDialogComponent, config).afterClosed().pipe(map(choice => choice === true));
}
