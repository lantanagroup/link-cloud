import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { FullTextTitleDirective } from './full-text-title.directive';
import { tooltipOf } from '../tooltip/tooltip.testing';

const LONG = 'Observation.value.ofType(Quantity).where(code.coding.exists(system = \'http://loinc.org\'))';

@Component({
  imports: [FullTextTitleDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <input id="box" appFullTextTitle style="width: 80px; font: 14px monospace" [value]="value()">
    <input id="hinted" [appFullTextTitle]="hint()" style="width: 80px; font: 14px monospace" [value]="value()">
    <span id="label" appFullTextTitle style="display: block; width: 80px; overflow: hidden; white-space: nowrap; text-overflow: ellipsis">{{ value() }}</span>
    <textarea id="area" appFullTextTitle rows="1" style="width: 80px; font: 14px monospace; resize: none">{{ value() }}</textarea>
  `
})
class HostComponent {
  readonly value = signal('Short');
  readonly hint = signal('Click to rename');
}

describe('FullTextTitleDirective', () => {
  let fixture: ComponentFixture<HostComponent>;

  const element = (id: string) => fixture.nativeElement.querySelector('#' + id) as HTMLElement;
  const hover = (id: string) => {
    element(id).dispatchEvent(new MouseEvent('mouseenter'));
    return tooltipOf(element(id)) || null;
  };
  const show = (value: string) => {
    fixture.componentInstance.value.set(value);
    fixture.detectChanges();
  };

  beforeEach(() => {
    fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
  });

  it('gives no tooltip while the text fits', () => {
    expect(hover('box')).toBeNull();
    expect(hover('label')).toBeNull();
  });

  it('shows the whole value of a text box too narrow for it', () => {
    show(LONG);
    expect(hover('box')).toBe(LONG);
  });

  it('shows the whole text of a label cut with an ellipsis', () => {
    show(LONG);
    expect(hover('label')).toBe(LONG);
  });

  it('shows the whole text of a text area that scrolls', () => {
    show(LONG);
    expect(hover('area')).toBe(LONG);
  });

  it('reads the text again on each hover: typed text that now fits drops the tooltip', () => {
    show(LONG);
    expect(hover('box')).toBe(LONG);
    (element('box') as HTMLInputElement).value = 'Short';
    expect(hover('box')).toBeNull();
  });

  it('keeps the hint while the text fits, and shows the text instead once it is cut', () => {
    expect(hover('hinted')).toBe('Click to rename');
    show(LONG);
    expect(hover('hinted')).toBe(LONG);
  });

  it('drops the tooltip when the pointer leaves and when the text changes', () => {
    show(LONG);
    for (const event of ['mouseleave', 'input']) {
      expect(hover('box')).toBe(LONG);
      element('box').dispatchEvent(new Event(event));
      expect(tooltipOf(element('box'))).withContext(event).toBe('');
    }
  });

  it('gives no tooltip for an empty box', () => {
    show('');
    fixture.componentInstance.hint.set('');
    fixture.detectChanges();
    expect(hover('hinted')).toBeNull();
  });
});
