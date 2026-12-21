import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { SelectComponent } from './select.component';

describe('SelectComponent', () => {
  let fixture: ComponentFixture<SelectComponent>;
  let chosen: string[];
  const field = () => (fixture.nativeElement as HTMLElement).querySelector('button.field') as HTMLButtonElement;
  const items = () => Array.from(document.querySelectorAll('.app-select-panel [mat-menu-item]')) as HTMLButtonElement[];

  function create(value: string | null, inputs: Record<string, unknown> = {}): void {
    TestBed.configureTestingModule({ imports: [SelectComponent], providers: [provideNoopAnimations()] });
    fixture = TestBed.createComponent(SelectComponent);
    fixture.componentRef.setInput('options', [{ value: 'ERROR', label: 'Error' }, { value: 'WARNING', label: 'Warning' }]);
    fixture.componentRef.setInput('value', value);
    fixture.componentRef.setInput('inputId', 'sev');
    Object.entries(inputs).forEach(([name, input]) => fixture.componentRef.setInput(name, input));
    chosen = [];
    fixture.componentInstance.valueChange.subscribe(next => chosen.push(next));
    fixture.detectChanges();
  }

  it('shows the chosen label, opens the choices with it ticked, and emits a new choice', () => {
    create('ERROR');
    expect(field().id).toBe('sev');
    expect(field().textContent?.trim()).toBe('Error');

    field().click();
    fixture.detectChanges();
    expect(items().map(item => item.textContent?.trim())).toEqual(['Error', 'Warning']);
    expect(items()[0].getAttribute('aria-checked')).toBe('true');

    items()[1].click();
    expect(chosen).toEqual(['WARNING']);
  });

  it('greys a placeholder when nothing is chosen, and shows a value that is not a choice', () => {
    create(null, { placeholder: 'Select severity' });
    expect(field().textContent?.trim()).toBe('Select severity');
    expect(field().classList).toContain('empty');

    fixture.componentRef.setInput('value', 'FATAL');
    fixture.detectChanges();
    expect(field().textContent?.trim()).toBe('FATAL');
  });

  it('can be disabled and marked invalid', () => {
    create('ERROR', { disabled: true, invalid: true });
    expect(field().disabled).toBeTrue();
    expect(field().getAttribute('aria-invalid')).toBe('true');
  });
});
