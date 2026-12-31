import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { IRubricCheck, IRubricDefinition } from '../../../../interfaces/validation/rubric.interface';
import { CheckEditorComponent } from './check-editor.component';
import { tooltipOf } from '../../../core/tooltip/tooltip.testing';

describe('CheckEditorComponent', () => {
  let fixture: ComponentFixture<CheckEditorComponent>;
  let changes: IRubricCheck[];
  const el = () => fixture.nativeElement as HTMLElement;
  const last = () => changes[changes.length - 1];

  const check: IRubricCheck = { id: 'c1', type: 'FHIRPATH', dimension: 'PLAUSIBILITY', severityOverride: 'ERROR', parameters: { expression: 'true' } };
  const definition: IRubricDefinition = {
    id: 'a.b', semver: '1.0.0', dimensions: ['CONFORMANCE', 'PLAUSIBILITY'],
    scoringPolicy: { type: 'piqi-check-status', rollup: 'worst-of' }, checks: [check]
  };

  function create(inputs: Record<string, unknown> = {}): void {
    TestBed.configureTestingModule({ imports: [CheckEditorComponent], providers: [provideNoopAnimations()] });
    fixture = TestBed.createComponent(CheckEditorComponent);
    fixture.componentRef.setInput('check', check);
    fixture.componentRef.setInput('index', 0);
    fixture.componentRef.setInput('dimensions', definition.dimensions);
    fixture.componentRef.setInput('uid', 't');
    Object.entries(inputs).forEach(([name, value]) => fixture.componentRef.setInput(name, value));
    changes = [];
    fixture.componentInstance.checkChange.subscribe(value => {
      changes.push(value);
      fixture.componentRef.setInput('check', value);
    });
    fixture.detectChanges();
  }

  /** Opens a dropdown and picks a choice; the choices are drawn in an overlay at the end of <body>. */
  function choose(selector: string, label: string): void {
    (el().querySelector(selector) as HTMLButtonElement).click();
    fixture.detectChanges();
    const items = Array.from(document.querySelectorAll('.cdk-overlay-container [role=option]')) as HTMLElement[];
    // an option shows its name, and under it the service's description when there is one
    items.find(item => item.querySelector('.option-label')?.textContent?.trim() === label)!.click();
    fixture.detectChanges();
  }

  it('names the types and describes them as the service settings do', () => {
    create({ settings: { checkTypes: [
      { type: 'FHIRPATH', parameters: [], supported: true, label: 'FHIRPath', description: 'Evaluates a FHIRPath expression.' },
      { type: 'VALUESET', parameters: [], supported: true, label: 'Value set', description: 'Checks that a code is in a value set.' }
    ] } });
    (el().querySelector('#t-type') as HTMLButtonElement).click();
    fixture.detectChanges();
    const items = Array.from(document.querySelectorAll('.cdk-overlay-container [role=option]'));
    expect(items.map(item => item.querySelector('.option-label')?.textContent?.trim())).toEqual(['FHIRPath', 'Value set']);
    expect(items[1].querySelector('small')?.textContent?.trim()).toBe('Checks that a code is in a value set.');
  });

  it('changing the type pins its dimension and swaps the settings fields', () => {
    create();
    expect(el().querySelector('#t-expression')).not.toBeNull();
    choose('#t-type', 'FHIR conformance');
    expect(last().dimension).toBe('CONFORMANCE');
    expect((el().querySelector('#t-dimension') as HTMLButtonElement).disabled).toBeTrue();
    expect(el().querySelector('#t-expression')).toBeNull();
    expect(el().querySelector('#t-profile')).not.toBeNull();
  });

  it('Test check is off, with the reason, while the scoring settings have a problem', () => {
    create();
    const button = () => el().querySelector('.btn.test') as HTMLButtonElement;
    expect(button().disabled).toBeFalse();
    expect(tooltipOf(button())).toBe('Try this check against a sample');
    fixture.componentRef.setInput('testBlocked', true);
    fixture.detectChanges();
    expect(button().disabled).toBeTrue();
    expect(tooltipOf(button())).toBe('Fix the scoring settings first');
  });

  it('Test check is off, with the reason, while the form has edits not saved', () => {
    create();
    const button = () => el().querySelector('.btn.test') as HTMLButtonElement;
    fixture.componentRef.setInput('changed', true);
    fixture.detectChanges();
    expect(button().disabled).toBeTrue();
    expect(tooltipOf(button())).toBe('Save the check first');
    fixture.componentRef.setInput('testBlocked', true);
    fixture.detectChanges();
    expect(tooltipOf(button())).withContext('the scoring problem is named first').toBe('Fix the scoring settings first');
  });

  it('turns a check off', () => {
    create();
    (el().querySelector('.switch') as HTMLButtonElement).click();
    expect(last().enabled).toBeFalse();
  });

  it('offers to add a dimension the rubric does not score', () => {
    create({ check: { ...check, type: 'COMPLETENESS', dimension: 'COMPLETENESS' } });
    const added: string[] = [];
    fixture.componentInstance.addDimension.subscribe(dimension => added.push(dimension));
    (el().querySelector('.link') as HTMLButtonElement).click();
    expect(added).toEqual(['COMPLETENESS']);
  });

  it('takes a weight only for numeric scoring, showing the service\'s default weight', () => {
    create({ settings: { numericScoringDefaults: { acceptable: 90, acceptableWithWarnings: 70, warningCredit: 0.5, weight: 1 } } });
    const label = () => el().querySelector('label[for="t-weight"]') as HTMLElement;
    expect((el().querySelector('#t-weight') as HTMLInputElement).disabled).toBeTrue();
    expect(label().querySelector('.req')).withContext('not asked for: no required mark').toBeNull();

    fixture.componentRef.setInput('numeric', true);
    fixture.detectChanges();
    const weight = el().querySelector('#t-weight') as HTMLInputElement;
    expect(weight.disabled).toBeFalse();
    expect(label().querySelector('.req')?.textContent).toBe('*');
    expect(weight.getAttribute('aria-required')).toBe('true');
    expect(weight.value).toBe('1');
    weight.value = '40';
    weight.dispatchEvent(new Event('input'));
    expect(last().weight).toBe(40);
  });

  it('lists above Save check only the problems no field shows, each message once', () => {
    const problems = [
      { path: 'checks[c1].parameters.expression', message: 'invalid FHIRPath expression', field: 'parameters.expression', checkIndex: 0 },
      { path: 'checks[c1]', message: 'check is not allowed here', field: '', checkIndex: 0 }
    ];
    create({ problems, showProblems: true });
    expect(el().textContent?.split('invalid FHIRPath expression').length).withContext('shown once, under the expression').toBe(2);
    expect(el().querySelector('.problems')?.textContent?.trim()).toBe('check is not allowed here');
  });

  it('shows the problems once Save check has been tried', () => {
    const problems = [{ path: 'checks[c1].id', message: 'Enter an id for the check.', field: 'id', checkIndex: 0 }];
    create({ problems });
    expect(el().textContent).not.toContain('Enter an id for the check.');
    fixture.componentRef.setInput('showProblems', true);
    fixture.detectChanges();
    // once, under its field: the list above Save check is for problems with no field of their own
    expect(el().textContent?.split('Enter an id for the check.').length).toBe(2);
    expect(el().querySelector('.problems')).toBeNull();
    expect((el().querySelector('#t-id') as HTMLInputElement).getAttribute('aria-invalid')).toBe('true');
  });

  it('shows the id\'s problems as it is typed, before Save check, and only the id\'s', () => {
    const problems = [
      { path: 'checks[c1].id', message: 'Only lowercase letters, numbers, dots and hyphens', field: 'id', checkIndex: 0 },
      { path: 'checks[c1].parameters.expression', message: 'Expression is required', field: 'parameters.expression', checkIndex: 0 }
    ];
    create({ problems });
    expect(el().textContent).not.toContain('Only lowercase letters');
    const idBox = el().querySelector('#t-id') as HTMLInputElement;
    idBox.value = 'Bad_Id';
    idBox.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(el().textContent).toContain('Only lowercase letters, numbers, dots and hyphens');
    expect(idBox.getAttribute('aria-invalid')).toBe('true');
    expect(el().textContent).withContext('the other fields wait for Save check').not.toContain('Expression is required');
  });

  it('shows the type, dimension and severity in dropdowns, and changes the severity', () => {
    create();
    expect(el().querySelector('#t-type')?.textContent?.trim()).toBe('FHIRPath');
    expect(el().querySelector('#t-dimension')?.textContent?.trim()).toBe('Plausibility');
    choose('#t-severity', 'Warning');
    expect(last().severityOverride).toBe('WARNING');
  });
});
