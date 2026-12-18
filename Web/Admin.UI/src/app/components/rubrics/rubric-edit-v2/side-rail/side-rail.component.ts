import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { RubricVersionStatus } from '../../../../interfaces/validation/rubric.interface';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { ReadinessItem } from '../state/rubric-editor.store';

/**
 * The editor's right-hand column (V8 mockup): the publishing checklist with its progress bar, and the dry
 * run card. Clicking a checklist item asks the page to scroll to the card it is about (`go`).
 * The dry run itself comes in a later step; the card shows when it last ran.
 */
@Component({
  selector: 'rb-side-rail',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe],
  templateUrl: './side-rail.component.html',
  styleUrl: './side-rail.component.scss'
})
export class SideRailComponent {
  readonly status = input.required<RubricVersionStatus>();
  readonly readiness = input.required<ReadinessItem[]>();
  /** Problems to fix before publishing (draft only). */
  readonly issueCount = input(0);
  readonly checkCount = input(0);
  readonly dirty = input(false);
  readonly dryRunCompletedAt = input<string | null | undefined>();
  /** A check with the service is in flight. */
  readonly validating = input(false);
  readonly go = output<ReadinessItem['target']>();
  /** The issues item was clicked: show the issues card. */
  readonly showIssues = output<void>();
  /** Check for problems was clicked. Not named `validate`, so it reads as a request, not a result. */
  readonly validateDraft = output<void>();

  protected readonly text = RUBRIC_V2_TEXT.rail;
  protected readonly locked = computed(() => this.status() !== 'DRAFT');
  protected readonly done = computed(() => this.readiness().filter(item => item.ok).length);
  protected readonly total = computed(() => this.readiness().length);
  protected readonly todo = computed(() => this.total() - this.done() + (this.issueCount() ? 1 : 0));
  protected readonly headline = computed(() => this.status() === 'PUBLISHED' ? this.text.donePublished
    : this.status() === 'RETIRED' ? this.text.doneRetired : this.text.readyToPublish);
  protected readonly items = computed(() => this.readiness().map(item => ({ ...item, label: this.label(item) })));

  private label(item: ReadinessItem): string {
    switch (item.key) {
      case 'dimensions':
        return this.text.dimensionsItem;
      case 'checks':
        return this.text.checksItem;
      default:
        return item.ok ? this.text.dryRunDone
          : this.dryRunCompletedAt() && this.dirty() ? this.text.dryRunStale : this.text.dryRunTodo;
    }
  }
}
