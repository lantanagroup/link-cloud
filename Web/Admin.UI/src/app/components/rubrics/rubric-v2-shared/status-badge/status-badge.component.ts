import { booleanAttribute, ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { RubricVersionStatus } from '../../../../interfaces/validation/rubric.interface';
import { StatusPillComponent, StatusPillTone } from '../../../core/status-pill/status-pill.component';
import { statusLabel } from '../../rubric-display';
import { RUBRIC_V2_TEXT } from '../rubric-v2-text.constants';

const TONES: Record<RubricVersionStatus, StatusPillTone> = {
  DRAFT: 'warning',
  PUBLISHED: 'success',
  RETIRED: 'neutral'
};

/**
 * A rubric version's status, drawn by the core status pill. This component only decides the tone and the
 * words: a retired version says whether it was ever published ("Retired · was published" / "was draft").
 */
@Component({
  selector: 'rb-status-badge',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [StatusPillComponent],
  template: `<app-status-pill [tone]="tone()" [label]="label()" [detail]="detail()" />`,
  styles: [`:host { display: inline-flex; }`]
})
export class StatusBadgeComponent {
  readonly status = input.required<RubricVersionStatus>();
  /** When the version was published, if ever; decides "was published" or "was draft" for a retired one. */
  readonly publishedAt = input<string | undefined>();
  /** What a retired version was retired from, for callers that know that instead of publishedAt. */
  readonly retiredFrom = input<RubricVersionStatus | undefined>();
  /** Only the status, never what a retired version was: for the rubric list. */
  readonly brief = input(false, { transform: booleanAttribute });

  protected readonly tone = computed(() => TONES[this.status()]);
  protected readonly label = computed(() => statusLabel(this.status()));
  protected readonly detail = computed(() => this.brief() || this.status() !== 'RETIRED' ? undefined
    : (this.retiredFrom() ? this.retiredFrom() === 'PUBLISHED' : !!this.publishedAt())
      ? RUBRIC_V2_TEXT.status.wasPublished : RUBRIC_V2_TEXT.status.wasDraft);
}
