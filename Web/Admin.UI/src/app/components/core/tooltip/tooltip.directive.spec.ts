import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { ComponentFixture, fakeAsync, flush, TestBed } from '@angular/core/testing';

import { TooltipDirective } from './tooltip.directive';

@Component({
  imports: [TooltipDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<button disabled [appTooltip]="text()">Save</button>`
})
class HostComponent {
  readonly text = signal('Nothing to save');
}

describe('TooltipDirective', () => {
  let fixture: ComponentFixture<HostComponent>;
  const hover = () => {
    fixture.nativeElement.querySelector('button').dispatchEvent(new MouseEvent('mouseenter'));
    flush();
    fixture.detectChanges();
    return document.querySelector('.app-tooltip');
  };

  beforeEach(() => {
    fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
  });

  it('shows the text in the app\'s tooltip, on a disabled button too', fakeAsync(() => {
    expect(hover()?.textContent?.trim()).toBe('Nothing to save');
  }));

  it('shows nothing without text', fakeAsync(() => {
    fixture.componentInstance.text.set('');
    fixture.detectChanges();
    expect(hover()).toBeNull();
  }));
});
