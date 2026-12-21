import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { SelectComponent, SelectOption } from './select.component';

describe('SelectComponent', () => {
  let fixture: ComponentFixture<SelectComponent>;
  let chosen: string[];
  const field = () => (fixture.nativeElement as HTMLElement).querySelector('button') as HTMLButtonElement;
  const options = () => Array.from(document.querySelectorAll('.cdk-overlay-container [role=option]')) as HTMLElement[];
  const listbox = () => document.querySelector('.cdk-overlay-container [role=listbox]') as HTMLElement | null;

  function create(value: string | null, inputs: Record<string, unknown> = {}): void {
    TestBed.configureTestingModule({ imports: [SelectComponent] });
    fixture = TestBed.createComponent(SelectComponent);
    fixture.componentRef.setInput('options', [{ value: 'ERROR', label: 'Error', description: 'Stops it' }, { value: 'WARNING', label: 'Warning' }]);
    fixture.componentRef.setInput('value', value);
    fixture.componentRef.setInput('inputId', 'sev');
    Object.entries(inputs).forEach(([name, input]) => fixture.componentRef.setInput(name, input));
    chosen = [];
    fixture.componentInstance.value.subscribe(next => chosen.push(next as string));
    fixture.detectChanges();
  }

  function openIt(): void {
    field().click();
    fixture.detectChanges();
  }

  afterEach(() => {
    // the overlay container outlives the fixture
    document.querySelectorAll('.cdk-overlay-container').forEach(container => container.replaceChildren());
  });

  it('shows the chosen label, lists the choices as a listbox with it selected, and emits a new choice', () => {
    create('ERROR');
    expect(field().id).toBe('sev');
    expect(field().getAttribute('aria-haspopup')).toBe('listbox');
    expect(field().textContent?.trim()).toBe('Error');

    openIt();
    expect(field().getAttribute('aria-expanded')).toBe('true');
    expect(listbox()).not.toBeNull();
    expect(options().map(option => option.textContent?.trim())).toEqual(['ErrorStops it', 'Warning']);
    expect(options()[0].getAttribute('aria-selected')).toBe('true');

    options()[1].click();
    fixture.detectChanges();
    expect(chosen).toEqual(['WARNING']);
    expect(listbox()).toBeNull();
    expect(document.activeElement).toBe(field());
  });

  it('changes nothing when the current choice is picked again', () => {
    create('ERROR');
    openIt();
    options()[0].click();
    fixture.detectChanges();
    expect(chosen).toEqual([]);
    expect(listbox()).toBeNull();
  });

  it('closes on Escape without choosing, and opens from the keyboard', () => {
    create('ERROR');
    field().dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown' }));
    fixture.detectChanges();
    expect(listbox()).not.toBeNull();
    document.body.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    fixture.detectChanges();
    expect(listbox()).toBeNull();
    expect(chosen).toEqual([]);
  });

  it('greys a placeholder when nothing is chosen, and shows a value that is not a choice', () => {
    create(null, { placeholder: 'Select severity' });
    expect(field().textContent?.trim()).toBe('Select severity');
    expect(field().classList).toContain('empty');

    fixture.componentRef.setInput('value', 'FATAL');
    fixture.detectChanges();
    expect(field().textContent?.trim()).toBe('FATAL');
  });

  it('treats an empty value as a choice, such as "All"', () => {
    create('');
    fixture.componentRef.setInput('options', [{ value: '', label: 'All versions' }, { value: '1.0.0', label: 'v1.0.0' }]);
    fixture.detectChanges();
    expect(field().textContent?.trim()).toBe('All versions');
    expect(field().classList).not.toContain('empty');
    openIt();
    expect(options()[0].getAttribute('aria-selected')).toBe('true');
  });

  it('can be disabled and marked invalid, and then does not open', () => {
    create('ERROR', { disabled: true, invalid: true });
    expect(field().disabled).toBeTrue();
    expect(field().getAttribute('aria-invalid')).toBe('true');
    field().dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown' }));
    fixture.detectChanges();
    expect(listbox()).toBeNull();
  });

  it('draws as a pill that names what is chosen, with no arrow while disabled', () => {
    create('WARNING', { appearance: 'pill', ariaLabel: 'Severity' });
    expect(field().classList).toContain('pill');
    expect(field().getAttribute('aria-label')).toBe('Severity: Warning');
    expect(field().querySelector('.chev')).not.toBeNull();

    fixture.componentRef.setInput('disabled', true);
    fixture.detectChanges();
    expect(field().querySelector('.chev')).toBeNull();
  });
});

@Component({
  imports: [SelectComponent],
  template: `<app-select ariaLabel="Version" [options]="options" [(value)]="semver" />`
})
class TwoWayHostComponent {
  options: SelectOption[] = [{ value: '1.0.0', label: 'v1.0.0' }, { value: '2.0.0', label: 'v2.0.0' }];
  semver = signal('1.0.0');
}

describe('SelectComponent with [(value)]', () => {
  it('keeps the bound value in step with the choice', () => {
    TestBed.configureTestingModule({ imports: [TwoWayHostComponent] });
    const fixture = TestBed.createComponent(TwoWayHostComponent);
    fixture.detectChanges();
    ((fixture.nativeElement as HTMLElement).querySelector('app-select button') as HTMLButtonElement).click();
    fixture.detectChanges();
    (document.querySelectorAll('.cdk-overlay-container [role=option]')[1] as HTMLElement).click();
    fixture.detectChanges();
    expect(fixture.componentInstance.semver()).toBe('2.0.0');
    document.querySelectorAll('.cdk-overlay-container').forEach(container => container.replaceChildren());
  });
});
