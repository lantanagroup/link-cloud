import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { PillSelectComponent, SelectOption } from './pill-select.component';

@Component({
  imports: [PillSelectComponent],
  template: `<app-pill-select [options]="options" [value]="value()" ariaLabel="Scored by" [disabled]="disabled()" (valueChange)="chosen.push($event); value.set($event)" />`
})
class HostComponent {
  options: SelectOption[] = [
    { value: 'a', label: 'Alpha', description: 'The first' },
    { value: 'b', label: 'Beta' }
  ];
  value = signal<string | null>('a');
  disabled = signal(false);
  chosen: string[] = [];
}

describe('PillSelectComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  const pill = () => (fixture.nativeElement as HTMLElement).querySelector('button.pill') as HTMLButtonElement;
  const items = () => Array.from(document.querySelectorAll('.app-pill-select-panel button[role=menuitemradio]')) as HTMLButtonElement[];

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [HostComponent], providers: [provideNoopAnimations()] });
    fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
  });

  it('shows the chosen label and names what is chosen', () => {
    expect(pill().textContent).toContain('Alpha');
    expect(pill().getAttribute('aria-label')).toContain('Scored by');
  });

  it('lists the options with the current one checked, and emits a new choice', () => {
    pill().click();
    fixture.detectChanges();
    expect(items().map(item => item.getAttribute('aria-checked'))).toEqual(['true', 'false']);
    expect(items()[0].textContent).toContain('The first');

    items()[1].click();
    fixture.detectChanges();
    expect(fixture.componentInstance.chosen).toEqual(['b']);
    expect(pill().textContent).toContain('Beta');
  });

  it('does not emit when the current option is picked again', () => {
    pill().click();
    fixture.detectChanges();
    items()[0].click();
    expect(fixture.componentInstance.chosen).toEqual([]);
  });

  it('is disabled when asked', () => {
    fixture.componentInstance.disabled.set(true);
    fixture.detectChanges();
    expect(pill().disabled).toBeTrue();
  });
});
