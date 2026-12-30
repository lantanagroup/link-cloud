import { ChangeDetectionStrategy, Component, computed, ElementRef, input, output, viewChild } from '@angular/core';

import { RubricVersionStatus } from '../../../../interfaces/validation/rubric.interface';
import { DateTimeComponent } from '../../../core/date-time/date-time.component';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { ReadinessItem } from '../state/rubric-editor.store';

/**
 * The editor's right-hand column (V8 mockup): the publishing checklist with its progress bar, and the dry
 * run card. Clicking a checklist item asks the page to scroll to the card it is about (`go`); the dry run item
 * opens the dry run page instead when a run can start, as in the mockup, and otherwise points at why it can't.
 * The dry run card says when it last ran and opens the dry run page (`dryRun`); unsaved edits must be saved first.
 */
@Component({
  selector: 'rb-side-rail',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DateTimeComponent],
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
  /** False while there are unsaved edits: a dry run runs the saved version. */
  readonly canRun = input(true);
  readonly dryRun = output<void>();
  readonly go = output<ReadinessItem['target']>();
  /** The issues item was clicked: show the issues card. */
  readonly showIssues = output<void>();

  protected readonly text = RUBRIC_V2_TEXT.rail;
  protected readonly locked = computed(() => this.status() !== 'DRAFT');
  protected readonly done = computed(() => this.readiness().filter(item => item.ok).length);
  protected readonly total = computed(() => this.readiness().length);
  protected readonly todo = computed(() => this.total() - this.done() + (this.issueCount() ? 1 : 0));
  protected readonly headline = computed(() => this.status() === 'PUBLISHED' ? this.text.donePublished
    : this.status() === 'RETIRED' ? this.text.doneRetired : this.text.readyToPublish);
  protected readonly items = computed(() => this.readiness().map(item => ({ ...item, label: this.label(item) })));
  /** Why Dry run is off, shown while it can't run. */
  private readonly why = viewChild<ElementRef<HTMLElement>>('why');

  /**
   * The dry run item opens the dry run when it can run; otherwise its card is shown with the reason focused, so the
   * click visibly answers. The other items show the card they are about.
   */
  protected open(item: ReadinessItem): void {
    if (item.target === 'dryRun' && this.canRun()) {
      this.dryRun.emit();
      return;
    }
    this.go.emit(item.target);
    if (item.target === 'dryRun') {
      this.why()?.nativeElement.focus({ preventScroll: true });
    }
  }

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
