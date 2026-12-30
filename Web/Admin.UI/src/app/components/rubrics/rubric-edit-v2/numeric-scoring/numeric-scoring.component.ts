import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { IRubricNumericRange, IRubricScoringPolicy, IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { numericDefaults, numericRanges } from '../state/scoring';

type ThresholdKey = 'acceptable' | 'acceptableWithWarnings';

/**
 * The settings of a numeric scoring policy (V8 mockup): two thresholds as sliders, and the credit a
 * "with warnings" result earns. Emits the whole policy on every change; the parent keeps it.
 */
@Component({
  selector: 'rb-numeric-scoring',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="grid">
      <section class="box" [attr.aria-label]="text.thresholds">
        <h3>{{ text.thresholds }}</h3>
        @for (slider of sliders(); track slider.key) {
          <div class="slider">
            <div class="top"><label [for]="'ns-' + slider.key">{{ slider.label }}</label><b>{{ slider.value }}</b></div>
            <input type="range" [attr.min]="slider.range?.min ?? null" [attr.max]="slider.range?.max ?? null" [step]="slider.step" [id]="'ns-' + slider.key" [value]="slider.value" [disabled]="disabled()"
                   (input)="setThreshold(slider.key, $any($event.target).value)">
          </div>
        }
      </section>
      <section class="box" [attr.aria-label]="text.creditPerStatus">
        <h3>{{ text.creditPerStatus }}</h3>
        <div class="row"><span class="pill ok">{{ text.acceptable }}</span><span class="value">1</span></div>
        <div class="row">
          <span><label class="pill warn" for="ns-credit">{{ text.withWarnings }}</label> <span class="req" aria-hidden="true">*</span></span>
          <input id="ns-credit" class="value" type="number" [attr.min]="creditRange()?.min ?? null" [attr.max]="creditRange()?.max ?? null" [step]="creditStep()" inputmode="decimal" aria-required="true"
                 [value]="credit() ?? ''" [disabled]="disabled()" (input)="setCredit($any($event.target).value)">
        </div>
        <div class="row"><span class="pill bad">{{ text.unacceptable }}</span><span class="value">0</span></div>
        <div class="row"><span class="pill inc">{{ text.inconclusive }}</span><span class="not-counted">{{ text.notCounted }}</span></div>
      </section>
    </div>
    @for (problem of problems(); track problem) {
      <p class="problem" role="alert">{{ problem }}</p>
    }
  `,
  styleUrl: './numeric-scoring.component.scss'
})
export class NumericScoringComponent {
  readonly policy = input.required<IRubricScoringPolicy>();
  readonly problems = input<string[]>([]);
  readonly disabled = input(false);
  /** The service's settings: the values the fields may take, and the defaults where the policy gives none. */
  readonly settings = input<IRubricSettings | null>(null);
  readonly policyChange = output<IRubricScoringPolicy>();

  protected readonly text = RUBRIC_V2_TEXT.numeric;
  private readonly defaults = computed(() => numericDefaults(this.settings()));
  private readonly ranges = computed(() => numericRanges(this.settings()));
  protected readonly creditRange = computed(() => this.ranges()?.warningCredit ?? null);
  protected readonly creditStep = computed(() => stepOf(this.creditRange(), 'any'));
  protected readonly sliders = computed(() => {
    const thresholds = this.thresholdsShown();
    const ranges = this.ranges();
    return [
      {
        key: 'acceptable' as const, label: this.text.acceptableAtOrAbove, range: ranges?.acceptable,
        step: stepOf(ranges?.acceptable, 1), value: thresholds.acceptable
      },
      {
        key: 'acceptableWithWarnings' as const, label: this.text.withWarningsAtOrAbove, range: ranges?.acceptableWithWarnings,
        step: stepOf(ranges?.acceptableWithWarnings, 1), value: thresholds.acceptableWithWarnings
      }
    ];
  });
  protected readonly credit = computed(() => this.policy().warningCredit ?? this.defaults()?.warningCredit ?? null);
  /** The policy's thresholds, or the service's defaults where it gives none. */
  private readonly thresholdsShown = computed(() => ({
    acceptable: this.policy().thresholds?.acceptable ?? this.defaults()?.acceptable ?? null,
    acceptableWithWarnings: this.policy().thresholds?.acceptableWithWarnings ?? this.defaults()?.acceptableWithWarnings ?? null
  }));

  protected setThreshold(key: ThresholdKey, raw: string): void {
    const policy = this.policy();
    const shown = this.thresholdsShown();
    const thresholds = {
      acceptable: shown.acceptable ?? Number.NaN,
      acceptableWithWarnings: shown.acceptableWithWarnings ?? Number.NaN,
      [key]: Number(raw)
    };
    this.policyChange.emit({ ...policy, thresholds });
  }

  /** An empty or half-typed box is kept as NaN, so the problem list says what is wrong instead of guessing. */
  protected setCredit(raw: string): void {
    this.policyChange.emit({ ...this.policy(), warningCredit: raw === '' ? Number.NaN : Number(raw) });
  }
}

/** The step a field moves by: 1 for whole numbers, 0.1 for one decimal; `fallback` when the range says neither. */
function stepOf(range: IRubricNumericRange | null | undefined, fallback: number | 'any'): number | 'any' {
  if (range?.wholeNumber) {
    return 1;
  }
  return range?.maxDecimals == null ? fallback : 10 ** -range.maxDecimals;
}
