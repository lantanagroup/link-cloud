import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { MultiSelectComponent } from './multi-select.component';

@Component({
  imports: [MultiSelectComponent],
  template: `<app-multi-select [options]="options" [selected]="selected()" label="+ add resource" searchPlaceholder="Search resources"
                               (selectedChange)="selected.set($event)" />`
})
class HostComponent {
  options = ['Patient', 'Encounter', 'Observation'];
  selected = signal<string[]>(['Observation']);
}

describe('MultiSelectComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  const trigger = () => (fixture.nativeElement as HTMLElement).querySelector('button.trigger') as HTMLButtonElement;
  const rows = () => Array.from(document.querySelectorAll('.pop .row')) as HTMLLabelElement[];
  const box = (name: string) => rows().find(row => row.textContent?.includes(name))!.querySelector('input') as HTMLInputElement;
  const search = () => document.querySelector('.pop .search input') as HTMLInputElement;

  function open(): void {
    trigger().click();
    fixture.detectChanges();
  }

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [HostComponent] });
    fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
  });

  afterEach(() => document.querySelectorAll('.cdk-overlay-container').forEach(container => container.innerHTML = ''));

  it('opens a checklist with the selected ones ticked', () => {
    expect(trigger().textContent).toContain('+ add resource');
    open();
    expect(trigger().getAttribute('aria-expanded')).toBe('true');
    expect(rows().length).toBe(3);
    expect(box('Observation').checked).toBeTrue();
    expect(box('Patient').checked).toBeFalse();
  });

  it('applies a tick at once, keeping the order of the options', () => {
    open();
    box('Patient').click();
    fixture.detectChanges();
    expect(fixture.componentInstance.selected()).toEqual(['Patient', 'Observation']);

    box('Observation').click();
    fixture.detectChanges();
    expect(fixture.componentInstance.selected()).toEqual(['Patient']);
  });

  it('filters by what is typed, and says when nothing matches', () => {
    open();
    search().value = 'enc';
    search().dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(rows().map(row => row.textContent?.trim())).toEqual(['Encounter']);

    search().value = 'zzz';
    search().dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(rows().length).toBe(0);
    expect(document.querySelector('.pop .none')?.textContent).toContain('No matches');
  });

  it('clears everything, and Done closes it', () => {
    open();
    (Array.from(document.querySelectorAll('.pop .link')) as HTMLButtonElement[])[0].click();
    fixture.detectChanges();
    expect(fixture.componentInstance.selected()).toEqual([]);

    (document.querySelector('.pop .done') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(document.querySelector('.pop')).toBeNull();
    expect(trigger().getAttribute('aria-expanded')).toBe('false');
  });
});
