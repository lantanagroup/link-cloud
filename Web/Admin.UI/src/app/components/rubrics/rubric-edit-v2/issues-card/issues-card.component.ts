import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { IRubricCheck } from '../../../../interfaces/validation/rubric.interface';
import { RubricIssue } from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

/** One line of the card: where the problem is, in the form's words, and what it is. */
interface IssueRow {
  issue: RubricIssue;
  where: string;
}

/**
 * The mockup's "N issues to fix" card, above the Overview: every problem in the draft, found by the client rules
 * as the user types or by the service when asked, each with Go to. Presentational: the page decides when it shows.
 */
@Component({
  selector: 'rb-issues-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './issues-card.component.html',
  styleUrls: ['../editor-cards.scss', './issues-card.component.scss']
})
export class IssuesCardComponent {
  readonly issues = input.required<RubricIssue[]>();
  /** The draft's checks, to name the check an issue is about. */
  readonly checks = input.required<IRubricCheck[]>();

  readonly goTo = output<RubricIssue>();
  /** Not named `close`, which is also a DOM event. */
  readonly hide = output<void>();

  protected readonly text = RUBRIC_V2_TEXT.issues;
  protected readonly rows = computed<IssueRow[]>(() => {
    const checks = this.checks();
    return this.issues().map(issue => ({ issue, where: issueWhere(issue, checks) }));
  });
}

/** Where an issue is, as the mockup names it: "Check #3 · birthdate-present", "Applies to", "Scoring". */
export function issueWhere(issue: RubricIssue, checks: IRubricCheck[]): string {
  const where = RUBRIC_V2_TEXT.issues.where;
  if (issue.checkIndex !== undefined) {
    return where.check(issue.checkIndex + 1, checks[issue.checkIndex]?.id?.trim() ?? '');
  }
  const field = issue.field || issue.path;
  const section = field.split(/[.[]/)[0];
  if (field.startsWith('applicableContext.workflowTags')) {
    return where.tags;
  }
  return (where.fields as Record<string, string>)[section] ?? (issue.path || where.rubric);
}
