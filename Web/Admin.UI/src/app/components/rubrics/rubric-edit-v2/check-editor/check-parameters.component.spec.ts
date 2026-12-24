import { ComponentFixture, TestBed } from '@angular/core/testing';

import { IRubricCheckParameters, RubricCheckType } from '../../../../interfaces/validation/rubric.interface';
import { CheckParametersComponent } from './check-parameters.component';

describe('CheckParametersComponent', () => {
  let fixture: ComponentFixture<CheckParametersComponent>;
  let changes: IRubricCheckParameters[];
  const el = () => fixture.nativeElement as HTMLElement;
  const last = () => changes[changes.length - 1];
  const button = (text: string) => (Array.from(el().querySelectorAll('button')) as HTMLButtonElement[]).find(b => b.textContent?.trim() === text)!;

  function create(type: RubricCheckType, parameters: IRubricCheckParameters, inputs: Record<string, unknown> = {}): void {
    TestBed.configureTestingModule({ imports: [CheckParametersComponent] });
    fixture = TestBed.createComponent(CheckParametersComponent);
    fixture.componentRef.setInput('type', type);
    fixture.componentRef.setInput('parameters', parameters);
    fixture.componentRef.setInput('uid', 'p');
    fixture.componentRef.setInput('typeOptions', [{ value: 'FHIRPATH', label: 'FHIRPath' }, { value: 'VALUESET', label: 'Value set' }]);
    Object.entries(inputs).forEach(([name, value]) => fixture.componentRef.setInput(name, value));
    changes = [];
    fixture.componentInstance.parametersChange.subscribe(value => {
      changes.push(value);
      fixture.componentRef.setInput('parameters', value);
    });
    fixture.detectChanges();
  }

  it('takes required profiles one to a line, keeping a blank line while typing', () => {
    create('FHIR_CONFORMANCE', { profiles: [] });
    const box = el().querySelector('#p-profile') as HTMLTextAreaElement;
    expect(box.tagName).toBe('TEXTAREA');
    box.value = ' http://example.org/StructureDefinition/a \n\nhttp://example.org/StructureDefinition/b';
    box.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(last().profiles).toEqual(['http://example.org/StructureDefinition/a', 'http://example.org/StructureDefinition/b']);

    box.value = 'http://example.org/StructureDefinition/a\n';
    box.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(last().profiles).toEqual(['http://example.org/StructureDefinition/a']);
    expect(box.value).toBe('http://example.org/StructureDefinition/a\n');

    box.value = '';
    box.dispatchEvent(new Event('input'));
    expect(last().profiles).toEqual([]);
  });

  it('shows saved profiles one to a line', () => {
    create('FHIR_CONFORMANCE', { profiles: ['http://x/a', 'http://x/b'] });
    expect((el().querySelector('#p-profile') as HTMLTextAreaElement).value).toBe('http://x/a\nhttp://x/b');
  });

  it('writes the failure message in a multi-line box', () => {
    create('FHIRPATH', { expression: 'Patient.name.exists()' });
    const box = el().querySelector('#p-message') as HTMLTextAreaElement;
    expect(box.tagName).toBe('TEXTAREA');
    box.value = 'Line one\nLine two';
    box.dispatchEvent(new Event('input'));
    expect(last().failureMessage).toBe('Line one\nLine two');
  });

  it('shows Validate codings on when it is not set, as the service treats it', () => {
    create('TERMINOLOGY', {});
    const toggle = el().querySelector('.switch') as HTMLButtonElement;
    expect(toggle.classList).toContain('on');
    toggle.click();
    expect(last().validateCodings).toBeFalse();
  });

  it('switches a value set to combined conditions and adds one', () => {
    create('VALUESET', { path: '', valueSet: '', system: '' });
    expect(el().querySelector('#p-path')).not.toBeNull();
    button('Combine conditions').click();
    fixture.detectChanges();
    expect(last()).toEqual({ matchMode: 'ANY', checks: [], failureMessage: '', code: '' });

    button('+ Add condition').click();
    fixture.detectChanges();
    expect(last().checks?.length).toBe(1);
    expect(el().querySelector('#p-c0-expression')).not.toBeNull();

    const expression = el().querySelector('#p-c0-expression') as HTMLTextAreaElement;
    expression.value = 'Patient.active';
    expression.dispatchEvent(new Event('input'));
    expect(last().checks?.[0].parameters?.expression).toBe('Patient.active');
  });

  it('does not offer to combine past the deepest level', () => {
    create('VALUESET', { path: '' }, { depth: 3, maxDepth: 3 });
    expect(button('Combine conditions').disabled).toBeTrue();
  });

  it('edits a custom check while the service can run one: plug-in, path and range', () => {
    create('CUSTOM', { customCheckId: '', path: '' }, { customEditable: true });
    expect(el().querySelector('.note')).toBeNull();
    const plugin = el().querySelector('#p-plugin') as HTMLInputElement;
    plugin.value = 'numeric-range';
    plugin.dispatchEvent(new Event('input'));
    const min = el().querySelector('#p-min') as HTMLInputElement;
    min.value = '40';
    min.dispatchEvent(new Event('input'));
    expect(last()).toEqual({ customCheckId: 'numeric-range', path: '', min: 40 });
    min.value = '';
    min.dispatchEvent(new Event('input'));
    expect(last().min).toBeUndefined();
  });

  it('shows a custom check read-only while custom checks are turned off on the service', () => {
    create('CUSTOM', { customCheckId: 'numeric-range', min: 1 });
    expect(el().querySelector('.note')?.textContent).toContain('turned off');
    expect((el().querySelector('#p-plugin') as HTMLInputElement).disabled).toBeTrue();
    expect((el().querySelector('#p-plugin') as HTMLInputElement).value).toBe('numeric-range');
  });

  it('shows the problems of its own fields only', () => {
    create('FHIRPATH', { expression: '' }, {
      issues: [
        { path: 'x', message: 'Enter a FHIRPath expression.', field: 'parameters.expression', checkIndex: 0 },
        { path: 'y', message: 'Not mine', field: 'parameters.checks[0].parameters.expression', checkIndex: 0 }
      ]
    });
    expect(el().textContent).toContain('Enter a FHIRPath expression.');
    expect(el().textContent).not.toContain('Not mine');
  });
});
