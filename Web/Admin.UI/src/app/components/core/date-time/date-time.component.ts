import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

import { DateTimeStyle, formatDateTime, formatUtc } from './date-time';

/**
 * A moment from a service, shown the one app-wide way (see ./date-time.ts): the viewer's local time with its zone,
 * the exact UTC time on hover, and the machine-readable value for assistive technology. Shows nothing without one.
 * It knows nothing about any feature.
 *
 * <app-date-time [at]="order.placedAt" />            18 Dec 2026, 6:34 PM EST
 * <app-date-time [at]="order.placedAt" show="date" />   18 Dec 2026
 */
@Component({
  selector: 'app-date-time',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `@if (text()) { <time [attr.datetime]="at()" [title]="utc()">{{ text() }}</time> }`
})
export class DateTimeComponent {
  readonly at = input<string | null | undefined>();
  readonly show = input<DateTimeStyle>('dateTime');

  protected readonly text = computed(() => formatDateTime(this.at(), this.show()));
  protected readonly utc = computed(() => formatUtc(this.at()));
}
