import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';

import {
  IRubricDefinition,
  IRubricScoringPolicy,
  IRubricSettings,
  RubricDimension
} from '../../../../interfaces/validation/rubric.interface';
import { FullTextTitleDirective } from '../../../core/full-text-title/full-text-title.directive';
import { MultiSelectComponent } from '../../../core/multi-select/multi-select.component';
import { SelectComponent, SelectOption } from '../../../core/select/select.component';
import { rollupLabel, scoringTypeLabel } from '../../rubric-display';
import { DEFAULT_DIMENSIONS, issuesFor, RubricIssue } from '../../rubric-draft';
import { dimensionDescription, dimensionName } from '../../rubric-v2-shared/settings-labels';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { NumericScoringComponent } from '../numeric-scoring/numeric-scoring.component';
import { hasRollup, isNumericScoring, rollups, scoringTypes, withScoringType } from '../state/scoring';
import { TooltipDirective } from '../../../core/tooltip/tooltip.directive';

/** The service's limits, used when its settings could not be read. */

type ContextList = 'fhirResources' | 'workflowTags';

/**
 * The Overview card: id and version (fixed once saved), description, owner, the dimensions it scores, what it applies to,
 * and how it is scored. Presentational: every edit is emitted as the whole changed definition (`definitionChange`),
 * and the page puts it in the store. For a published or retired version every input is disabled.
 */
@Component({
  selector: 'rb-overview-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FullTextTitleDirective, MultiSelectComponent, SelectComponent, NumericScoringComponent, TooltipDirective],
  templateUrl: './overview-card.component.html',
  styleUrls: ['../editor-cards.scss', './overview-card.component.scss']
})
export class OverviewCardComponent {
  readonly definition = input.required<IRubricDefinition>();
  readonly readOnly = input(false);
  /** A rubric not saved yet: its id and version can still be set. */
  readonly newRubric = input(false);
  readonly settings = input<IRubricSettings | null>(null);
  readonly issues = input<RubricIssue[]>([]);
  readonly numericProblems = input<string[]>([]);
  /** Named so a native `change` event bubbling from an input inside cannot be mistaken for it. */
  readonly definitionChange = output<IRubricDefinition>();
  /** Focus left the id or the version field of a new rubric: the page checks the pair with the service. */
  readonly idsLeft = output<void>();

  protected readonly text = RUBRIC_V2_TEXT.overview;
  /** The service's limits, from its settings; without them the box takes any length and the service judges it on save. */
  protected readonly descriptionMax = computed(() => this.settings()?.descriptionMaxLength ?? null);
  protected readonly ownerMax = computed(() => this.settings()?.ownerMaxLength ?? null);
  private readonly maxTag = computed(() => this.settings()?.workflowTagMaxLength ?? null);
  /** One over the limit, so a too-long tag can be typed and the reason shown, rather than cut off without a word. */
  protected readonly tagBoxMax = computed(() => { const max = this.maxTag(); return max === null ? null : max + 1; });
  /** Why the typed tag was not added; cleared as soon as the user types again. */
  protected readonly tagError = signal<string | null>(null);

  private readonly allDimensions = computed<RubricDimension[]>(() => {
    const fromService = this.settings()?.dimensions;
    return fromService?.length ? fromService : DEFAULT_DIMENSIONS;
  });
  private readonly maxEntries = computed(() => this.settings()?.maxApplicableContextEntries ?? null);

  protected readonly dimensions = computed(() => {
    const used = new Set(this.definition().dimensions);
    return this.allDimensions().map(id => ({ id, on: used.has(id) }));
  });
  protected readonly selectedDimensions = computed(() => this.definition().dimensions);

  protected dimensionLabel(dimension: RubricDimension): string {
    return dimensionName(dimension, this.settings());
  }

  /** What the dimension measures, shown when its chip is hovered. */
  protected dimensionHint(dimension: RubricDimension): string {
    return dimensionDescription(dimension, this.settings()) ?? '';
  }
  protected readonly resources = computed(() => this.definition().applicableContext?.fhirResources ?? []);
  protected readonly tags = computed(() => this.definition().applicableContext?.workflowTags ?? []);
  /** The service's resource types, plus any the rubric lists that the service does not, so they can be removed. */
  protected readonly resourceOptions = computed(() => {
    const known = this.settings()?.fhirResourceTypes ?? [];
    return [...known, ...this.resources().filter(resource => !known.includes(resource))];
  });

  protected readonly policy = computed(() => this.definition().scoringPolicy);
  protected readonly scoringOptions = computed<SelectOption[]>(() => {
    const types = scoringTypes(this.settings());
    const current = this.policy().type;
    return [...types, ...(current && !types.includes(current) ? [current] : [])].map(type => ({
      value: type,
      label: RUBRIC_V2_TEXT.scoringTypes[type]?.label ?? scoringTypeLabel(type),
      description: RUBRIC_V2_TEXT.scoringTypes[type]?.description
    }));
  });
  protected readonly rollupOptions = computed<SelectOption[]>(() => rollups(this.settings()).map(rollup => ({
    value: rollup,
    label: RUBRIC_V2_TEXT.rollups[rollup]?.label ?? rollupLabel(rollup),
    description: RUBRIC_V2_TEXT.rollups[rollup]?.description
  })));
  protected readonly showRollup = computed(() => !!this.policy().type && hasRollup(this.policy().type, this.settings()));
  protected readonly numeric = computed(() => isNumericScoring(this.policy().type, this.settings()));

  protected issuesOf(field: string): RubricIssue[] {
    return issuesFor(this.issues(), field);
  }

  protected setText(field: 'id' | 'semver' | 'description' | 'owner', value: string): void {
    this.emit({ [field]: value });
  }

  /** Turns a dimension on or off, keeping the service's order. */
  protected toggleDimension(id: RubricDimension): void {
    const used = new Set(this.definition().dimensions);
    if (used.has(id)) {
      used.delete(id);
    } else {
      used.add(id);
    }
    this.emit({ dimensions: this.allDimensions().filter(dimension => used.has(dimension)) });
  }

  protected setResources(list: string[]): void {
    this.setList('fhirResources', list);
  }

  protected removeFrom(field: ContextList, value: string): void {
    const list = field === 'fhirResources' ? this.resources() : this.tags();
    this.setList(field, list.filter(item => item !== value));
  }

  /** Enter in the tag box: adds the tag, or says why not and keeps what was typed. */
  protected addTag(box: HTMLInputElement): void {
    const tag = box.value.trim();
    if (!tag) {
      return;
    }
    // the limits are the service's; without its settings the editor is read-only, so nothing is added here
    const maxTag = this.maxTag(), maxEntries = this.maxEntries();
    const error = this.tags().includes(tag) ? this.text.tagDuplicate(tag)
      : maxTag && tag.length > maxTag ? this.text.tagTooLong(maxTag)
      : maxEntries && this.tags().length >= maxEntries ? this.text.tooMany(maxEntries)
      : null;
    this.tagError.set(error);
    if (!error) {
      this.setList('workflowTags', [...this.tags(), tag]);
      box.value = '';
    }
  }

  protected setScoringType(type: string): void {
    this.emit({ scoringPolicy: withScoringType(this.policy(), type, this.settings()) });
  }

  protected setRollup(rollup: string): void {
    this.emit({ scoringPolicy: { ...this.policy(), rollup } });
  }

  protected setPolicy(policy: IRubricScoringPolicy): void {
    this.emit({ scoringPolicy: policy });
  }

  private setList(field: ContextList, list: string[]): void {
    this.emit({ applicableContext: { ...this.definition().applicableContext, [field]: list } });
  }

  private emit(patch: Partial<IRubricDefinition>): void {
    if (!this.readOnly()) {
      this.definitionChange.emit({ ...this.definition(), ...patch });
    }
  }
}
