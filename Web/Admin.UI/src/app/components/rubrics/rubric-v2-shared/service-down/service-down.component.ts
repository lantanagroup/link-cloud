import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

import { RUBRIC_V2_TEXT } from '../rubric-v2-text.constants';

/**
 * The one message a rubric page shows when the Validation service cannot be reached, in place of everything
 * that needs it, so a down service reads as one problem with one Try again, not a pile of failed parts and empty
 * counts. Extra actions (the editor's Back to the list) are projected after Try again.
 */
@Component({
  selector: 'rb-service-down',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="down" role="alert">
      <svg class="icon" width="22" height="22" viewBox="0 0 24 24" fill="none" aria-hidden="true">
        <circle cx="12" cy="12" r="9" stroke="currentColor" stroke-width="2"/>
        <path d="M12 7.5v5.5M12 16.5v.01" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"/>
      </svg>
      <div>
        <p class="heading" role="heading" [attr.aria-level]="level()">{{ text.heading }}</p>
        <p class="body">{{ text.body }}</p>
        <div class="actions">
          <button type="button" class="try" (click)="retry.emit()">{{ text.tryAgain }}</button>
          <ng-content />
        </div>
      </div>
    </div>
  `,
  styleUrl: './service-down.component.scss'
})
export class ServiceDownComponent {
  /** Its heading's level: 1 where it is the only thing on the page, as in the editor. */
  readonly level = input(2);
  readonly retry = output<void>();

  protected readonly text = RUBRIC_V2_TEXT.serviceDown;
}
