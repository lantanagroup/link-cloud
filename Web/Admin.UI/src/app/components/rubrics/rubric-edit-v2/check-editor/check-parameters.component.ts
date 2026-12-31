import { ChangeDetectionStrategy, Component, computed, forwardRef, input, output, signal } from '@angular/core';

import { IRubricCheck, IRubricCheckParameters, RubricCheckType } from '../../../../interfaces/validation/rubric.interface';
import { FullTextTitleDirective } from '../../../core/full-text-title/full-text-title.directive';
import { SelectComponent, SelectOption } from '../../../core/select/select.component';
import { checkKind, RubricCheckKind, RubricIssue } from '../../rubric-draft';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { defaultParameters } from '../state/checks';

/**
 * The settings of one check, by its type: a FHIRPath expression, required profiles, terminology options,
 * or a value set, either direct or as conditions combined with ANY or ALL. A condition has settings of its
 * own, so this component shows itself for each one, one level deeper, up to `maxDepth`.
 * Emits the whole changed parameters object; the check editor keeps it.
 */
@Component({
  selector: 'rb-check-parameters',
  changeDetection: ChangeDetectionStrategy.OnPush,
  // a condition's settings are this same form, one level deeper
  imports: [forwardRef(() => CheckParametersComponent), FullTextTitleDirective, SelectComponent],
  templateUrl: './check-parameters.component.html',
  styleUrl: './check-form.scss'
})
export class CheckParametersComponent {
  readonly type = input.required<RubricCheckType>();
  readonly parameters = input<IRubricCheckParameters | undefined>();
  readonly readOnly = input(false);
  /** The service can run custom checks (a plug-in is loaded), so their settings can be changed. */
  readonly customEditable = input(false);
  /** Every problem with the check; this level shows the ones under `fieldPrefix`. */
  readonly issues = input<RubricIssue[]>([]);
  /** Every problem, shown yet or not: a condition id's are shown as soon as it is typed in, as the check id's are. */
  readonly problems = input<RubricIssue[]>([]);
  /** The service's id limit, from its settings; none when they could not be read. */
  readonly idMaxLength = input<number | null>(null);
  /** The conditions whose id has been typed in. */
  private readonly idsEdited = signal<ReadonlySet<number>>(new Set());
  /** Where this level's fields sit in the check: '' at the top, `parameters.checks[0].` for a condition. */
  readonly fieldPrefix = input('');
  readonly depth = input(1);
  /** The service's limits, from its settings; null when they could not be read (the editor is read-only then). */
  readonly maxDepth = input<number | null>(null);
  readonly maxConditions = input<number | null>(null);
  readonly maxProfiles = input<number | null>(null);
  readonly codeMaxLength = input<number | null>(null);
  readonly regexMaxLength = input<number | null>(null);
  readonly textMaxLength = input<number | null>(null);
  /** The id findings of a condition are reported under: `parent.condition`. */
  readonly ownerId = input('');
  /** The types a condition may have, with the service's names and descriptions. */
  readonly typeOptions = input<SelectOption<RubricCheckType>[]>([]);
  private readonly types = computed(() => this.typeOptions().map(option => option.value));
  /** Makes element ids unique when several checks are open. */
  readonly uid = input.required<string>();
  readonly parametersChange = output<IRubricCheckParameters>();

  protected readonly text = RUBRIC_V2_TEXT.checks;
  /** The ways conditions may combine, from the service's settings (`matchModes`). */
  readonly matchModes = input<string[]>(['ANY', 'ALL']);
  protected readonly matchOptions = computed<SelectOption<string>[]>(() => this.matchModes().map(mode => ({
    value: mode,
    label: mode === 'ANY' ? this.text.matchAny : mode === 'ALL' ? this.text.matchAll : mode
  })));
  /** A check that names no mode is combined with ANY by the service. */
  protected readonly matchMode = computed(() => this.params().matchMode || 'ANY');
  protected readonly params = computed(() => this.parameters() ?? {});
  /** A condition whose type is not listed still shows it: the field falls back to the value. */
  protected readonly kind = computed(() => checkKind({ type: this.type(), parameters: this.parameters() }));
  protected readonly conditions = computed(() => this.params().checks ?? []);
  protected readonly profiles = computed(() => this.params().profiles ?? []);
  /**
   * The profiles box, one URL to a line. What was typed is kept while it still means the same list, so a new
   * empty line or spaces being typed are not taken away; a list changed from outside shows one URL to a line.
   */
  private readonly profilesTyped = signal<string | null>(null);
  protected readonly profilesText = computed(() => {
    const typed = this.profilesTyped();
    const list = this.profiles();
    return typed !== null && sameList(profileLines(typed), list) ? typed : list.join('\n');
  });
  /**
   * The service runs a terminology check with validateCodings on when the setting is missing, so the switch
   * shows it on too.
   */
  protected readonly validateCodings = computed(() => this.params().validateCodings !== false);
  protected readonly canNest = computed(() => this.maxDepth() === null || this.depth() < this.maxDepth()!);
  protected readonly canAddCondition = computed(() => this.maxConditions() === null || this.conditions().length < this.maxConditions()!);
  protected readonly customLocked = computed(() => this.readOnly() || !this.customEditable());

  protected issuesOf(name: string): RubricIssue[] {
    return this.issuesAt(`${this.fieldPrefix()}parameters.${name}`);
  }

  protected childPrefix(index: number): string {
    return `${this.fieldPrefix()}parameters.checks[${index}].`;
  }

  protected conditionIssues(index: number): RubricIssue[] {
    return this.issuesAt(`${this.childPrefix(index)}id`, this.idsEdited().has(index) ? this.problems() : this.issues());
  }

  /** The issues all belong to one check, so only the field is compared. */
  private issuesAt(field: string, issues = this.issues()): RubricIssue[] {
    return issues.filter(issue => issue.field === field);
  }

  protected setConditionId(index: number, id: string): void {
    this.idsEdited.update(edited => new Set(edited).add(index));
    this.updateCondition(index, { id });
  }

  protected set(name: keyof IRubricCheckParameters, value: unknown): void {
    this.parametersChange.emit({ ...this.params(), [name]: value });
  }

  /** A cleared number field drops the setting; the browser hands over '' for anything that is not a number. */
  protected setNumber(name: 'min' | 'max', raw: string): void {
    this.set(name, raw.trim() === '' ? undefined : Number(raw));
  }

  protected setMode(combine: boolean): void {
    if (combine === (this.kind() === 'combined')) {
      return;
    }
    this.parametersChange.emit(combine
      ? { matchMode: 'ANY', checks: [], failureMessage: '', code: '' }
      : defaultParameters('VALUESET'));
  }

  /** Every line is kept as typed, duplicates and all, so the check's problems can point them out. */
  protected setProfiles(text: string): void {
    this.profilesTyped.set(text);
    this.set('profiles', profileLines(text));
  }

  protected addCondition(): void {
    const first = this.types().includes('FHIRPATH') ? 'FHIRPATH' : this.types()[0];
    this.set('checks', [...this.conditions(), { id: '', type: first, parameters: defaultParameters(first) }]);
  }

  protected removeCondition(index: number): void {
    // the conditions after it move up one place, and their edited marks with them
    this.idsEdited.update(edited => new Set([...edited].filter(at => at !== index).map(at => at > index ? at - 1 : at)));
    this.set('checks', this.conditions().filter((_, at) => at !== index));
  }

  protected updateCondition(index: number, patch: Partial<IRubricCheck>): void {
    this.set('checks', this.conditions().map((condition, at) => at === index ? { ...condition, ...patch } : condition));
  }

  protected setConditionType(index: number, type: RubricCheckType): void {
    this.updateCondition(index, { type, parameters: defaultParameters(type) });
  }
}

/** The URLs in the profiles box: one to a line, blank lines and the spaces around each left out. */
function profileLines(text: string): string[] {
  return text.split(/\r?\n/).map(line => line.trim()).filter(line => line.length > 0);
}

function sameList(a: readonly string[], b: readonly string[]): boolean {
  return a.length === b.length && a.every((value, i) => value === b[i]);
}

/** The parameters each kind of check draws a field for, with its messages under it (see the template). */
const FIELDS_BY_KIND: Record<RubricCheckKind, readonly string[]> = {
  expression: ['expression', 'code'],
  conformance: ['profiles'],
  terminology: ['valueSetWhitelistRegex'],
  custom: ['customCheckId', 'path', 'min', 'max', 'code'],
  valueset: ['path', 'valueSet', 'system'],
  combined: ['code', 'checks']
};

/**
 * Whether this form shows a problem with `field` under the field itself, so the check form's summary need not
 * repeat it. A condition of a combined check is drawn by this form one level deeper, so its fields count too.
 */
export function shownByParameters(kind: RubricCheckKind, field: string): boolean {
  if (kind === 'combined' && field.startsWith('parameters.checks[')) {
    return true;
  }
  return field.startsWith('parameters.') && FIELDS_BY_KIND[kind].includes(field.slice('parameters.'.length));
}
