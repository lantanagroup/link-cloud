import { Component, input } from '@angular/core';

/** A number and what it counts, with a coloured top edge. */
@Component({
  selector: 'app-kpi-card',
  template: `<span class="kpi-card__value">{{ value() }}</span><span class="kpi-card__label">{{ label() }}</span>`,
  styleUrl: './kpi-card.component.scss',
  host: { class: 'kpi-card', '[style.--kpi-card-accent]': 'accent()' }
})
export class KpiCardComponent {
  readonly value = input.required<number | string>();
  readonly label = input.required<string>();
  /** The top edge's colour. */
  readonly accent = input('#8fb0d6');
}
