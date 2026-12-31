import { TestBed } from '@angular/core/testing';

import { DATE_TIME_CONFIG, DateTimeComponent } from './date-time.component';
import { formatDateTime, formatUtc } from './date-time';
import { tooltipOf } from '../tooltip/tooltip.testing';

describe('date and time', () => {
  const at = '2026-12-18T23:34:22Z';

  it('shows the moment in the viewer\'s zone, without naming it', () => {
    expect(formatDateTime(at, { timeZone: 'America/New_York' })).toBe('18 Dec 2026, 6:34 PM');
    // the day moves with the zone
    expect(formatDateTime(at, { timeZone: 'Asia/Kolkata' })).toBe('19 Dec 2026, 5:04 AM');
  });

  it('names the zone when asked', () => {
    const zoned = (iso: string, timeZone: string) => formatDateTime(iso, { showZone: true, timeZone });
    expect(zoned(at, 'America/New_York')).toBe('18 Dec 2026, 6:34 PM EST');
    expect(zoned('2026-07-04T16:05:00Z', 'America/Los_Angeles')).toBe('4 Jul 2026, 9:05 AM PDT');
    // India is named as people say it
    expect(zoned(at, 'Asia/Kolkata')).toBe('19 Dec 2026, 5:04 AM IST');
    // a zone with no common name the browser knows is named by its offset
    expect(zoned(at, 'Asia/Dubai')).toBe('19 Dec 2026, 3:34 AM GMT+4');
  });

  it('shows the date alone when asked', () => {
    expect(formatDateTime(at, { style: 'date', timeZone: 'America/New_York' })).toBe('18 Dec 2026');
    expect(formatDateTime(at, { style: 'date', timeZone: 'Asia/Kolkata' })).toBe('19 Dec 2026');
  });

  it('gives the exact UTC time for the hover, to the second', () => {
    expect(formatUtc(at)).toBe('18 Dec 2026, 23:34:22 UTC');
    expect(formatUtc('2026-01-05T00:00:09Z')).toBe('5 Jan 2026, 00:00:09 UTC');
  });

  it('shows nothing for a missing or unreadable moment', () => {
    expect(formatDateTime(undefined)).toBe('');
    expect(formatDateTime('not a date')).toBe('');
    expect(formatUtc(null)).toBe('');
  });

  it('draws a time element with the UTC time on hover', () => {
    const fixture = TestBed.createComponent(DateTimeComponent);
    fixture.componentRef.setInput('at', at);
    fixture.detectChanges();
    const time = (fixture.nativeElement as HTMLElement).querySelector('time')!;
    expect(time.getAttribute('datetime')).toBe(at);
    expect(tooltipOf(time)).toBe('18 Dec 2026, 23:34:22 UTC');
    expect(time.textContent).toBe(formatDateTime(at));

    expect(time.textContent).not.toMatch(/[A-Z]{3}$|GMT/);

    fixture.componentRef.setInput('showZone', true);
    fixture.detectChanges();
    expect(time.textContent).toBe(formatDateTime(at, { showZone: true }));

    fixture.componentRef.setInput('at', null);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('time')).toBeNull();
  });
});

describe('date and time, zone names switched on app-wide', () => {
  it('names the zone everywhere', () => {
    TestBed.configureTestingModule({ providers: [{ provide: DATE_TIME_CONFIG, useValue: { showZone: true } }] });
    const fixture = TestBed.createComponent(DateTimeComponent);
    fixture.componentRef.setInput('at', '2026-12-18T23:34:22Z');
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toBe(formatDateTime('2026-12-18T23:34:22Z', { showZone: true }));
  });
});
