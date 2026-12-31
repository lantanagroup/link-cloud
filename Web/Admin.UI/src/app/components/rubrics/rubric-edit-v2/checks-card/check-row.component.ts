import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { IRubricCheck, IRubricSettings, RubricDimension } from '../../../../interfaces/validation/rubric.interface';
import { FullTextTitleDirective } from '../../../core/full-text-title/full-text-title.directive';
import { RubricIssue } from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { CheckEditorComponent } from '../check-editor/check-editor.component';
import { TooltipDirective } from '../../../core/tooltip/tooltip.directive';

/** A check open for editing (or collapsed with its edits kept): its own copy, apart from the draft. */
export interface OpenCheck {
  draft: IRubricCheck;
  open: boolean;
  /** Save check was tried, or the saved check already had problems: they are shown. */
  tried: boolean;
}

/**
 * One row of the Checks card: its head (select, drag grip, id, chips, duplicate, remove) and, when open,
 * the check editor. A component of its own, with OnPush and signal inputs, so with a hundred checks a
 * change to one row (or ticking Select all) re-renders only the rows whose inputs changed.
 * Every input is a plain value or an object that keeps its identity until it really changes.
 */
@Component({
  selector: 'rb-check-row',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CheckEditorComponent, FullTextTitleDirective, TooltipDirective],
  templateUrl: './check-row.component.html',
  styleUrl: './check-row.component.scss',
  host: {
    class: 'ck',
    '[class.open]': 'open()',
    '[class.is-off]': 'shown().enabled === false',
    '[class.draggable]': 'draggable()'
  }
})
export class CheckRowComponent {
  /** The saved check, or for a new one its copy. */
  readonly check = input.required<IRubricCheck>();
  readonly entry = input<OpenCheck | undefined>();
  readonly index = input.required<number>();
  readonly isNew = input(false);
  readonly selected = input(false);
  readonly readOnly = input(false);
  readonly atLimit = input(false);
  /** A search is on: the card can't be reordered then, so the grip is hidden. */
  readonly searching = input(false);
  readonly dimensions = input.required<RubricDimension[]>();
  readonly numeric = input(false);
  readonly settings = input<IRubricSettings | null>(null);
  /** What stops the open copy from being saved. */
  readonly problems = input<RubricIssue[]>([]);
  /** The draft's problems with this check, shown while it is collapsed. */
  readonly issues = input<RubricIssue[]>([]);
  /** What the service found wrong with this check; shown in the open form beside the client's problems. */
  readonly serverIssues = input<RubricIssue[]>([]);
  /** Test check is off: the scoring policy has a problem. */
  readonly testBlocked = input(false);
  /**
   * What the open form shows: the copy's own problems, then the service's for any field the copy does not already
   * flag. Only the copy's own block Save check, so a fix can always be saved.
   */
  protected readonly formProblems = computed(() => {
    const own = this.problems();
    const server = this.serverIssues();
    if (!server.length) {
      return own;
    }
    const flagged = new Set(own.map(problem => problem.field));
    const extra = server.filter(issue => !flagged.has(issue.field));
    return extra.length ? [...own, ...extra] : own;
  });

  readonly toggleOpen = output<void>();
  readonly toggleSelected = output<void>();
  readonly duplicate = output<void>();
  readonly remove = output<void>();
  readonly edit = output<IRubricCheck>();
  readonly saveCheck = output<void>();
  readonly discard = output<void>();
  readonly addDimension = output<RubricDimension>();
  /** Test check: try this saved check against a sample (off while its form has edits not saved). */
  readonly test = output<void>();

  protected readonly text = RUBRIC_V2_TEXT.checks;
  protected readonly open = computed(() => !!this.entry()?.open);
  protected readonly shown = computed(() => this.open() ? this.entry()!.draft : this.check());
  /** Compared only when this row's own check or copy changes. */
  protected readonly changed = computed(() => {
    const entry = this.entry();
    return !!entry && (this.isNew() || JSON.stringify(entry.draft) !== JSON.stringify(this.check()));
  });
  protected readonly name = computed(() => this.shown().id.trim() || (this.isNew() ? this.text.newCheck : this.text.untitled));
  protected readonly draggable = computed(() => !this.readOnly() && !this.isNew() && !this.open() && !this.searching());
  /** The Duplicate button's tooltip: why it is off at the check limit (only set with settings), else what it does. */
  protected readonly duplicateTitle = computed(() =>
    this.atLimit() ? this.text.duplicateAtLimit(this.settings()?.maxChecks ?? 0) : this.text.duplicate(this.name()));
  protected readonly uid = computed(() => (this.isNew() ? 'ckn' : 'ck') + this.index());
}
