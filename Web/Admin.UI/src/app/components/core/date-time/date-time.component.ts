import { ChangeDetectionStrategy, Component, computed, inject, InjectionToken, input } from '@angular/core';

import { DateTimeStyle, formatDateTime, formatUtc } from './date-time';
import { TooltipDirective } from '../tooltip/tooltip.directive';

/** App-wide choices for app-date-time; provide it to change them everywhere at once. */
export interface DateTimeConfig {
  /** Name the viewer's zone after the time (EST, IST). Off: the UTC time on hover already pins the moment. */
  showZone: boolean;
}

export const DATE_TIME_CONFIG = new InjectionToken<DateTimeConfig>('DATE_TIME_CONFIG', {
  providedIn: 'root',
  factory: () => ({ showZone: false })
});

/**
 * A moment from a service, shown the one app-wide way (see ./date-time.ts): the viewer's local time, the exact
 * UTC time on hover, and the machine-readable value for assistive technology. Shows nothing without one.
 * It knows nothing about any feature.
 *
 * <app-date-time [at]="order.placedAt" />                     18 Dec 2026, 6:34 PM
 * <app-date-time [at]="order.placedAt" show="date" />         18 Dec 2026
 * <app-date-time [at]="order.placedAt" [showZone]="true" />   18 Dec 2026, 6:34 PM EST
 *
 * Zone names everywhere: providers: [{ provide: DATE_TIME_CONFIG, useValue: { showZone: true } }]
 */
@Component({
  selector: 'app-date-time',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TooltipDirective],
  template: `@if (text()) { <time [attr.datetime]="at()" [appTooltip]="utc()">{{ text() }}</time> }`
})
export class DateTimeComponent {
  private readonly config = inject(DATE_TIME_CONFIG);

  readonly at = input<string | null | undefined>();
  readonly show = input<DateTimeStyle>('dateTime');
  /** Overrides DATE_TIME_CONFIG for this one moment. */
  readonly showZone = input<boolean | undefined>(undefined);

  protected readonly text = computed(() =>
    formatDateTime(this.at(), { style: this.show(), showZone: this.showZone() ?? this.config.showZone }));
  protected readonly utc = computed(() => formatUtc(this.at()));
}
