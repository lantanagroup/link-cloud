import { TestBed } from '@angular/core/testing';

import { RUBRIC_V2_TEXT } from '../rubric-v2-text.constants';
import { ServiceDownComponent } from './service-down.component';

describe('ServiceDownComponent', () => {
  it('says the service is down in plain words, as an alert, with one Try again', () => {
    const fixture = TestBed.createComponent(ServiceDownComponent);
    let retried = 0;
    fixture.componentInstance.retry.subscribe(() => retried++);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const words = RUBRIC_V2_TEXT.serviceDown;

    expect(el.querySelector('[role="alert"]')).not.toBeNull();
    expect(el.querySelector('[role="heading"]')?.textContent?.trim()).toBe(words.heading);
    expect(el.querySelector('[role="heading"]')?.getAttribute('aria-level')).toBe('2');
    expect(el.textContent).toContain(words.body);
    const buttons = el.querySelectorAll('button');
    expect(buttons.length).toBe(1);
    buttons[0].click();
    expect(retried).toBe(1);
  });

  it('takes the heading level of the page it is on', () => {
    const fixture = TestBed.createComponent(ServiceDownComponent);
    fixture.componentRef.setInput('level', 1);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('[role="heading"]')?.getAttribute('aria-level')).toBe('1');
  });
});
