import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { RubricVersionStatus } from '../../../../interfaces/validation/rubric.interface';
import { StatusPillComponent, StatusPillTone } from '../../../core/status-pill/status-pill.component';
import { statusLabel } from '../../rubric-display';

const TONES: Record<RubricVersionStatus, StatusPillTone> = {
  DRAFT: 'warning',
  PUBLISHED: 'success',
  RETIRED: 'neutral'
};

/**
 * A rubric version's status, drawn by the core status pill: only the status, so a retired version says "Retired"
 * (only a published version can be retired, so there is nothing more to say).
 */
@Component({
  selector: 'rb-status-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [StatusPillComponent],
  template: `<app-status-pill [tone]="tone()" [label]="label()" />`,
  styles: [`:host { display: inline-flex; }`]
})
export class StatusBadgeComponent {
  readonly status = input.required<RubricVersionStatus>();

  protected readonly tone = computed(() => TONES[this.status()]);
  protected readonly label = computed(() => statusLabel(this.status()));
}
