import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';

import {
  IRubricCheck,
  IRubricCheckParameters,
  IRubricSettings,
  RubricCheckType,
  RubricDimension,
  RubricSeverity
} from '../../../../interfaces/validation/rubric.interface';
import { FullTextTitleDirective } from '../../../core/full-text-title/full-text-title.directive';
import { SelectComponent } from '../../../core/select/select.component';
import { severityLabel } from '../../rubric-display';
import { checkKind, customChecksSupported, issuesFor, requiredDimension, RubricIssue } from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { checkTypeOption, dimensionName, dimensionOption } from '../../rubric-v2-shared/settings-labels';
import { checkTypes, matchModes, severities, withCheckType } from '../state/checks';
import { numericDefaults } from '../state/scoring';
import { CheckParametersComponent, shownByParameters } from './check-parameters.component';
import { TooltipDirective } from '../../../core/tooltip/tooltip.directive';

/**
 * The form of one open check (V8 mockup): id, position, on or off, type, dimension, severity, weight, and
 * the settings of its type. It edits its own copy (`check`, kept by the Checks card) and emits each change;
 * Save check puts the copy into the draft, Cancel drops it. A locked version shows it disabled, with Close.
 */
@Component({
  selector: 'rb-check-editor',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CheckParametersComponent, FullTextTitleDirective, SelectComponent, TooltipDirective],
  templateUrl: './check-editor.component.html',
  styleUrls: ['./check-form.scss', './check-editor.component.scss']
})
export class CheckEditorComponent {
  /** The open copy of the check. */
  readonly check = input.required<IRubricCheck>();
  /** Its place in the list, from 0; a new check is placed after the last. */
  readonly index = input.required<number>();
  /** The rubric's dimensions; passed instead of the whole definition, so typing a description elsewhere does not touch every open check. */
  readonly dimensions = input.required<RubricDimension[]>();
  /** The rubric is scored numerically, so the weight can be set. */
  readonly numeric = input(false);
  readonly settings = input<IRubricSettings | null>(null);
  readonly readOnly = input(false);
  /** What stops the copy from being saved; shown once Save check has been tried. */
  readonly problems = input<RubricIssue[]>([]);
  readonly showProblems = input(false);
  /** The copy differs from the saved check, so Save check has something to do. */
  readonly changed = input(false);
  readonly uid = input.required<string>();
  /** Test check is off: the scoring policy has a problem, and a test is scored with it. */
  readonly testBlocked = input(false);

  readonly checkChange = output<IRubricCheck>();
  readonly saveCheck = output<void>();
  /** Cancel or Close. Not named `cancel`, which is also a DOM event. */
  readonly discard = output<void>();
  readonly addDimension = output<RubricDimension>();
  /** Test check: try this check against a sample. Off while the form has edits not saved (`changed`). */
  readonly test = output<void>();

  protected readonly text = RUBRIC_V2_TEXT.checks;
  /** The weight shown, and sent on save, when the check has none yet. */
  protected readonly defaultWeight = computed(() => numericDefaults(this.settings())?.weight ?? null);
  protected readonly types = computed(() => checkTypes(this.settings()));
  protected readonly severities = computed(() => severities(this.settings()));
  protected readonly pinned = computed(() => requiredDimension(this.check().type, this.settings()));
  /** The supported types, plus the check's own when the service no longer lists it, so the field can show it. */
  protected readonly typeOptions = computed(() => withOwn(this.types(), this.check().type).map(type => checkTypeOption(type, this.settings())));
  /** The types a condition of a combined value set may have, named as the service names them. */
  protected readonly conditionTypeOptions = computed(() => this.types().map(type => checkTypeOption(type, this.settings())));
  /** The rubric's dimensions, plus the check's own when the rubric does not score it. */
  protected readonly dimensionSelectOptions = computed(() => withOwn(this.dimensions(), this.check().dimension)
    .map(dimension => dimensionOption(dimension, this.settings())));
  /** The service sends severities as codes only, so their names are the local ones (rubric-display.ts). */
  protected readonly severityOptions = computed(() => withOwn(this.severities(), this.check().severityOverride)
    .map(severity => ({ value: severity, label: severityLabel(severity) })));
  protected readonly missingDimension = computed(() => {
    const own = this.check().dimension;
    return own && !this.dimensions().includes(own) ? own : null;
  });
  protected dimensionLabel(dimension: RubricDimension): string {
    return dimensionName(dimension, this.settings());
  }

  protected readonly enabled = computed(() => this.check().enabled !== false);
  /** The service's limits, from its settings; none when they could not be read (the editor is read-only then). */
  protected readonly maxDepth = computed(() => this.settings()?.maxCombinatorDepth ?? null);
  /** The service's id limit, for the check and its conditions; none when its settings could not be read. */
  protected readonly idMaxLength = computed(() => this.settings()?.idMaxLength ?? null);
  protected readonly maxConditions = computed(() => this.settings()?.maxCombinatorChecks ?? null);
  protected readonly maxProfiles = computed(() => this.settings()?.maxProfiles ?? null);
  protected readonly codeMaxLength = computed(() => this.settings()?.codeMaxLength ?? null);
  protected readonly regexMaxLength = computed(() => this.settings()?.regexMaxLength ?? null);
  protected readonly textMaxLength = computed(() => this.settings()?.checkTextMaxLength ?? null);
  protected readonly matchModes = computed(() => matchModes(this.settings()));
  protected readonly customEditable = computed(() => customChecksSupported(this.settings()));
  /** The problems shown, once tried; "the rubric does not include" is shown with its own Add button instead. */
  protected readonly shown = computed(() => this.showProblems()
    ? this.problems().filter(problem => !(problem.field === 'dimension' && this.missingDimension()))
    : []);

  /**
   * The problems listed above Save check: only those with no field of their own to show them under, so each
   * message appears once, as in the mockup (a check-level one, or a parameter this type has no field for).
   */
  protected readonly unplaced = computed(() => {
    const kind = checkKind(this.check());
    return this.shown().filter(problem => !OWN_FIELDS.has(problem.field) && !shownByParameters(kind, problem.field));
  });

  /** The id has been typed in: its problems show as it is typed, like the rubric id's, not only after Save check. */
  protected readonly idEdited = signal(false);
  protected readonly idProblems = computed(() => this.showProblems() ? this.problemsOf('id')
    : this.idEdited() ? issuesFor(this.problems(), 'id', this.index()) : []);

  protected problemsOf(field: string): RubricIssue[] {
    return issuesFor(this.shown(), field, this.index());
  }

  protected set(patch: Partial<IRubricCheck>): void {
    this.checkChange.emit({ ...this.check(), ...patch });
  }

  protected setType(type: RubricCheckType): void {
    this.checkChange.emit(withCheckType(this.check(), type, this.dimensions(), this.settings()));
  }

  protected setSeverity(severity: RubricSeverity): void {
    this.set({ severityOverride: severity });
  }

  protected setDimension(dimension: RubricDimension): void {
    this.set({ dimension });
  }

  /** An empty or half-typed weight is kept as NaN, so the problem says what is wrong. */
  protected setWeight(raw: string): void {
    this.set({ weight: raw === '' ? Number.NaN : Number(raw) });
  }

  protected setParameters(parameters: IRubricCheckParameters): void {
    this.set({ parameters });
  }
}

/** The check's own fields that show their problems under themselves (see the template). */
const OWN_FIELDS = new Set(['id', 'dimension', 'severityOverride', 'weight']);

function withOwn<T extends string>(list: readonly T[], own: T | null | undefined): T[] {
  return own && !list.includes(own) ? [...list, own] : [...list];
}
