import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

import { IRubricScoringPolicy } from '../../../../interfaces/validation/rubric.interface';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { NUMERIC_DEFAULTS } from '../state/scoring';

type ThresholdKey = 'acceptable' | 'acceptableWithWarnings';

/**
 * The settings of a numeric scoring policy (V8 mockup): two thresholds as sliders, and the credit a
 * "with warnings" result earns. Emits the whole policy on every change; the parent keeps it.
 * Shown only behind the rubricsV2.numericScoring flag, because the Validation service cannot save it yet.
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
            <input type="range" min="0" max="100" step="1" [id]="'ns-' + slider.key" [value]="slider.value" [disabled]="disabled()"
                   (input)="setThreshold(slider.key, $any($event.target).value)">
          </div>
        }
      </section>
      <section class="box" [attr.aria-label]="text.creditPerStatus">
        <h3>{{ text.creditPerStatus }}</h3>
        <div class="row"><span class="pill ok">{{ text.acceptable }}</span><span class="value">1</span></div>
        <div class="row">
          <label class="pill warn" for="ns-credit">{{ text.withWarnings }}</label>
          <input id="ns-credit" class="value" type="number" min="0" max="1" step="0.1" inputmode="decimal"
                 [value]="credit()" [disabled]="disabled()" (input)="setCredit($any($event.target).value)">
        </div>
        <div class="row"><span class="pill bad">{{ text.unacceptable }}</span><span class="value">0</span></div>
        <div class="row"><span class="pill inc">{{ text.inconclusive }}</span><span class="not-counted">{{ text.notCounted }}</span></div>
      </section>
    </div>
    @for (problem of problems(); track problem) {
      <p class="problem" role="alert">{{ problem }}</p>
    }
    @if (!disabled()) {
      <p class="note">{{ text.notSavedYet }}</p>
    }
  `,
  styleUrl: './numeric-scoring.component.scss'
})
export class NumericScoringComponent {
  readonly policy = input.required<IRubricScoringPolicy>();
  readonly problems = input<string[]>([]);
  readonly disabled = input(false);
  readonly policyChange = output<IRubricScoringPolicy>();

  protected readonly text = RUBRIC_V2_TEXT.numeric;
  protected readonly sliders = computed(() => {
    const thresholds = this.policy().thresholds;
    return [
      { key: 'acceptable' as const, label: this.text.acceptableAtOrAbove, value: thresholds?.acceptable ?? NUMERIC_DEFAULTS.acceptable },
      {
        key: 'acceptableWithWarnings' as const, label: this.text.withWarningsAtOrAbove,
        value: thresholds?.acceptableWithWarnings ?? NUMERIC_DEFAULTS.acceptableWithWarnings
      }
    ];
  });
  protected readonly credit = computed(() => this.policy().warningCredit ?? NUMERIC_DEFAULTS.warningCredit);

  protected setThreshold(key: ThresholdKey, raw: string): void {
    const policy = this.policy();
    const thresholds = {
      acceptable: policy.thresholds?.acceptable ?? NUMERIC_DEFAULTS.acceptable,
      acceptableWithWarnings: policy.thresholds?.acceptableWithWarnings ?? NUMERIC_DEFAULTS.acceptableWithWarnings,
      [key]: Number(raw)
    };
    this.policyChange.emit({ ...policy, thresholds });
  }

  /** An empty or half-typed box is kept as NaN, so the problem list says what is wrong instead of guessing. */
  protected setCredit(raw: string): void {
    this.policyChange.emit({ ...this.policy(), warningCredit: raw === '' ? Number.NaN : Number(raw) });
  }
}
