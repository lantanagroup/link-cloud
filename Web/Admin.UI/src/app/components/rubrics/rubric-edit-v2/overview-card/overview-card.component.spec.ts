import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { IRubricDefinition } from '../../../../interfaces/validation/rubric.interface';
import { OverviewCardComponent } from './overview-card.component';

describe('OverviewCardComponent', () => {
  let fixture: ComponentFixture<OverviewCardComponent>;
  let emitted: IRubricDefinition[];
  const el = () => fixture.nativeElement as HTMLElement;
  const last = () => emitted[emitted.length - 1];

  const definition: IRubricDefinition = {
    id: 'piqi.patient', semver: '1.2.0', title: 'Patient', owner: '',
    dimensions: ['CONFORMANCE', 'COMPLETENESS'],
    applicableContext: { fhirResources: ['Patient'], workflowTags: ['inpatient'] },
    scoringPolicy: { type: 'piqi-dimension-scorecard', rollup: 'worst-of' },
    checks: []
  };

  function create(inputs: Partial<{ readOnly: boolean; numericScoring: boolean; definition: IRubricDefinition }> = {}): void {
    TestBed.configureTestingModule({ imports: [OverviewCardComponent], providers: [provideNoopAnimations()] });
    fixture = TestBed.createComponent(OverviewCardComponent);
    fixture.componentRef.setInput('definition', inputs.definition ?? definition);
    fixture.componentRef.setInput('readOnly', inputs.readOnly ?? false);
    fixture.componentRef.setInput('numericScoring', inputs.numericScoring ?? false);
    emitted = [];
    fixture.componentInstance.definitionChange.subscribe(value => {
      emitted.push(value);
      fixture.componentRef.setInput('definition', value);
    });
    fixture.detectChanges();
  }

  it('locks the id and version, and emits typed title changes', () => {
    create();
    expect((el().querySelector('#ov-id') as HTMLInputElement).disabled).toBeTrue();
    expect((el().querySelector('#ov-version') as HTMLInputElement).disabled).toBeTrue();
    const title = el().querySelector('#ov-title') as HTMLInputElement;
    title.value = 'Patient basics';
    title.dispatchEvent(new Event('input'));
    expect(last().title).toBe('Patient basics');
  });

  it('shows all five dimensions, and toggles one in the service order', () => {
    create();
    expect(el().querySelectorAll('.tag-button').length).toBe(2);
    expect(el().querySelectorAll('.tag-off').length).toBe(3);

    (el().querySelector('.tag-off') as HTMLButtonElement).click(); // Terminology
    expect(last().dimensions).toEqual(['CONFORMANCE', 'TERMINOLOGY', 'COMPLETENESS']);

    fixture.detectChanges();
    (el().querySelector('.tag-button') as HTMLButtonElement).click(); // Conformance
    expect(last().dimensions).toEqual(['TERMINOLOGY', 'COMPLETENESS']);
  });

  it('adds a tag on Enter, refuses a duplicate, and removes one', () => {
    create();
    const box = el().querySelector('.tag-input') as HTMLInputElement;
    box.value = ' outpatient ';
    box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    expect(last().applicableContext?.workflowTags).toEqual(['inpatient', 'outpatient']);
    expect(box.value).toBe('');

    box.value = 'inpatient';
    box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    fixture.detectChanges();
    expect(emitted.length).toBe(1);
    expect(el().textContent).toContain('"inpatient" is already added');

    (el().querySelector('[aria-label="Remove outpatient"]') as HTMLButtonElement).click();
    expect(last().applicableContext?.workflowTags).toEqual(['inpatient']);
  });

  it('shows "combined using" for a scorecard only', () => {
    create();
    expect(el().querySelectorAll('app-pill-select').length).toBe(2);
    fixture.componentRef.setInput('definition', { ...definition, scoringPolicy: { type: 'piqi-pass-fail' } });
    fixture.detectChanges();
    expect(el().querySelectorAll('app-pill-select').length).toBe(1);
  });

  it('shows the numeric settings for a numeric policy', () => {
    create({
      numericScoring: true,
      definition: { ...definition, scoringPolicy: { type: 'piqi-numeric-check-scorecard', thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 } }
    });
    expect(el().querySelector('rb-numeric-scoring')).not.toBeNull();
    expect(el().querySelectorAll('input[type=range]').length).toBe(2);
  });

  it('disables everything for a locked version, and lists only the scored dimensions', () => {
    create({ readOnly: true });
    expect((el().querySelector('#ov-title') as HTMLInputElement).disabled).toBeTrue();
    expect(el().querySelector('.tag-input')).toBeNull();
    expect(el().querySelector('app-multi-select')).toBeNull();
    expect(el().querySelector('.tag-off')).toBeNull();
    expect(el().querySelectorAll('.tag-x').length).toBe(0);
    expect((el().querySelector('app-pill-select button') as HTMLButtonElement).disabled).toBeTrue();
  });
});
