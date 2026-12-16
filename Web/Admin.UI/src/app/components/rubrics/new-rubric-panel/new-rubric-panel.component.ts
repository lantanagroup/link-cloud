import { NgTemplateOutlet } from '@angular/common';
import { Component, ViewEncapsulation, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';

import {
  IRubricDefinition,
  IRubricSummary,
  RubricDimension
} from '../../../interfaces/validation/rubric.interface';
import { SidePanelComponent } from '../../core/side-panel/side-panel.component';
import { dimensionLabel, rollupLabel, scoringTypeLabel } from '../rubric-display';
import {
  DEFAULT_DIMENSIONS,
  DEFAULT_ROLLUPS,
  DEFAULT_SCORING_POLICIES,
  RubricIssue,
  findIssues,
  issuesFor,
  newDefinition,
  rollupRequired
} from '../rubric-draft';
import { openInEditor } from '../rubric-editor/rubric-editor-state';

export type NewRubricStep = 'name' | 'scoring';

const STEP_FIELDS: Record<NewRubricStep, string[]> = {
  name: ['id', 'semver', 'title', 'owner'],
  scoring: ['dimensions', 'scoringPolicy.type', 'scoringPolicy.rollup']
};

/** What stops a step of the panel: the editor's own checks for the step's fields, and an id already taken. */
export function stepIssues(definition: IRubricDefinition, step: NewRubricStep, takenIds: string[]): RubricIssue[] {
  const issues = findIssues(definition).filter(found => found.checkIndex === undefined && STEP_FIELDS[step].includes(found.field));
  if (step === 'name' && !issuesFor(issues, 'id').length && takenIds.includes(definition.id.trim())) {
    issues.push({ path: 'id', field: 'id', message: 'A rubric with this id already exists. Add a version to it from its page instead.' });
  }
  return issues;
}

/**
 * The "New rubric" side panel: start new, copy an existing rubric, or import a file. It saves nothing: a new
 * rubric is handed to the new-rubric editor, where checks are added and the draft is saved, and a copy is
 * asked for through `copy`, which opens the most recently updated rubric's latest version in that editor,
 * where another can be chosen.
 */
@Component({
  selector: 'app-new-rubric-panel',
  imports: [FormsModule, NgTemplateOutlet, SidePanelComponent],
  templateUrl: './new-rubric-panel.component.html',
  // Styled by styles/rubric-list.scss, loaded once for the application.
  encapsulation: ViewEncapsulation.None
})
export class NewRubricPanelComponent {
  /** Every rubric: the ones to copy from, and the ids already taken. */
  readonly rubrics = input.required<IRubricSummary[]>();
  readonly closed = output<void>();
  /** The rubric to copy; its latest version opens in the editor under a free id. */
  readonly copy = output<IRubricSummary>();

  // shortcut: the service's defaults, not its settings; the editor checks against the settings before saving
  readonly dimensions = DEFAULT_DIMENSIONS;
  readonly scoringTypes = DEFAULT_SCORING_POLICIES.map(policy => policy.type);
  readonly rollups = DEFAULT_ROLLUPS;
  readonly dimensionLabel = dimensionLabel;
  readonly scoringTypeLabel = scoringTypeLabel;
  readonly rollupLabel = rollupLabel;

  started = false;
  step: NewRubricStep = 'name';
  definition: IRubricDefinition = { ...newDefinition(), dimensions: [] };
  /** Errors show once Next has been pressed on the step. */
  attempted = false;

  constructor(private router: Router) {
  }

  get stepIndex(): number {
    return this.step === 'name' ? 0 : 1;
  }

  get issues(): RubricIssue[] {
    return stepIssues(this.definition, this.step, this.rubrics().map(rubric => rubric.rubricId));
  }

  get needsRollup(): boolean {
    return rollupRequired(this.definition.scoringPolicy.type);
  }

  messages(field: string): string[] {
    return this.attempted ? issuesFor(this.issues, field).map(found => found.message) : [];
  }

  begin(): void {
    this.started = true;
    this.step = 'name';
    this.attempted = false;
  }

  /** Copies the most recently updated rubric; the editor offers the others. */
  copyExisting(): void {
    const source = this.rubrics()[0];
    if (source) {
      this.copy.emit(source);
    }
  }

  importFile(): void {
    void this.router.navigate(['/rubrics', '-', 'import']);
  }

  back(): void {
    if (this.step === 'scoring') {
      this.step = 'name';
    } else {
      this.started = false;
    }
    this.attempted = false;
  }

  next(): void {
    this.attempted = true;
    if (this.issues.length) {
      return;
    }
    this.attempted = false;
    if (this.step === 'name') {
      this.step = 'scoring';
    } else {
      void openInEditor(this.router, this.trimmed(), 'New rubric. Add its checks, then save it as a draft.');
    }
  }

  toggleDimension(dimension: RubricDimension): void {
    const chosen = this.definition.dimensions;
    this.definition.dimensions = chosen.includes(dimension)
      ? chosen.filter(d => d !== dimension)
      : this.dimensions.filter(d => d === dimension || chosen.includes(d));
  }

  setScoringType(type: string): void {
    // The service refuses a roll-up on a policy that takes none, so it is dropped rather than kept hidden.
    this.definition.scoringPolicy = rollupRequired(type)
      ? { type, rollup: this.definition.scoringPolicy.rollup ?? DEFAULT_ROLLUPS[0] }
      : { type };
  }

  /** The panel's definition with the typed text trimmed. */
  private trimmed(): IRubricDefinition {
    const { id, semver, title, owner } = this.definition;
    return { ...this.definition, id: id.trim(), semver: semver.trim(), title: title?.trim() ?? '', owner: owner?.trim() ?? '' };
  }
}
