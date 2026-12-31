import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { IRubricDefinition, IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import { OverviewCardComponent } from './overview-card.component';

describe('OverviewCardComponent', () => {
  let fixture: ComponentFixture<OverviewCardComponent>;
  let emitted: IRubricDefinition[];
  const el = () => fixture.nativeElement as HTMLElement;
  const last = () => emitted[emitted.length - 1];

  const definition: IRubricDefinition = {
    id: 'piqi.patient', semver: '1.2.0', description: 'Patient', owner: '',
    dimensions: ['CONFORMANCE', 'COMPLETENESS'],
    applicableContext: { fhirResources: ['Patient'], workflowTags: ['inpatient'] },
    scoringPolicy: { type: 'piqi-dimension-status', rollup: 'worst-of' },
    checks: []
  };

  function create(inputs: Partial<{ readOnly: boolean; definition: IRubricDefinition }> = {}): void {
    TestBed.configureTestingModule({ imports: [OverviewCardComponent], providers: [provideNoopAnimations()] });
    fixture = TestBed.createComponent(OverviewCardComponent);
    fixture.componentRef.setInput('definition', inputs.definition ?? definition);
    fixture.componentRef.setInput('readOnly', inputs.readOnly ?? false);
    emitted = [];
    fixture.componentInstance.definitionChange.subscribe(value => {
      emitted.push(value);
      fixture.componentRef.setInput('definition', value);
    });
    fixture.detectChanges();
  }

  it('locks the id and version, and emits typed description changes', () => {
    create();
    expect((el().querySelector('#ov-id') as HTMLInputElement).disabled).toBeTrue();
    expect((el().querySelector('#ov-version') as HTMLInputElement).disabled).toBeTrue();
    const description = el().querySelector('#ov-description') as HTMLTextAreaElement;
    description.value = 'Patient basics';
    description.dispatchEvent(new Event('input'));
    expect(last().description).toBe('Patient basics');
  });

  it('limits the description and owner to the service\'s lengths, and to none without its settings', () => {
    create();
    const description = () => el().querySelector('#ov-description') as HTMLTextAreaElement;
    const owner = () => el().querySelector('#ov-owner') as HTMLInputElement;
    expect(description().hasAttribute('maxlength')).toBeFalse();
    expect(owner().hasAttribute('maxlength')).toBeFalse();
    fixture.componentRef.setInput('settings', { descriptionMaxLength: 600, ownerMaxLength: 128 } as IRubricSettings);
    fixture.detectChanges();
    expect(description().getAttribute('maxlength')).toBe('600');
    expect(owner().getAttribute('maxlength')).toBe('128');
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
    expect(el().querySelectorAll('app-select[appearance=pill]').length).toBe(2);
    fixture.componentRef.setInput('definition', { ...definition, scoringPolicy: { type: 'piqi-pass-fail' } });
    fixture.detectChanges();
    expect(el().querySelectorAll('app-select[appearance=pill]').length).toBe(1);
  });

  it('shows the numeric settings for a numeric policy', () => {
    create({
      definition: { ...definition, scoringPolicy: { type: 'piqi-check-score', thresholds: { acceptable: 90, acceptableWithWarnings: 70 }, warningCredit: 0.5 } }
    });
    expect(el().querySelector('rb-numeric-scoring')).not.toBeNull();
    expect(el().querySelectorAll('input[type=range]').length).toBe(2);
  });

  it('disables everything for a locked version, and lists only the scored dimensions', () => {
    create({ readOnly: true });
    expect((el().querySelector('#ov-description') as HTMLTextAreaElement).disabled).toBeTrue();
    expect(el().querySelector('.tag-input')).toBeNull();
    expect(el().querySelector('app-multi-select')).toBeNull();
    expect(el().querySelector('.tag-off')).toBeNull();
    expect(el().querySelectorAll('.tag-x').length).toBe(0);
    expect((el().querySelector('app-select[appearance=pill] button') as HTMLButtonElement).disabled).toBeTrue();
  });
});
