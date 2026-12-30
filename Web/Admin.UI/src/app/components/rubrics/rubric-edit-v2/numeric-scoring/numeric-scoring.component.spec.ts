import { ComponentFixture, TestBed } from '@angular/core/testing';

import { IRubricScoringPolicy } from '../../../../interfaces/validation/rubric.interface';
import { SCORING_TYPES } from '../../scoring-types';
import { NumericScoringComponent } from './numeric-scoring.component';

describe('NumericScoringComponent', () => {
  let fixture: ComponentFixture<NumericScoringComponent>;
  let emitted: IRubricScoringPolicy[];
  const el = () => fixture.nativeElement as HTMLElement;
  const credit = () => el().querySelector('#ns-credit') as HTMLInputElement;

  function create(policy: IRubricScoringPolicy, problems: string[] = []): void {
    fixture = TestBed.createComponent(NumericScoringComponent);
    fixture.componentRef.setInput('policy', policy);
    fixture.componentRef.setInput('problems', problems);
    emitted = [];
    fixture.componentInstance.policyChange.subscribe(value => emitted.push(value));
    fixture.detectChanges();
  }

  const policy: IRubricScoringPolicy = {
    type: SCORING_TYPES.checkScore, thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.5
  };

  it('shows the thresholds and the warning credit', () => {
    create(policy);
    expect((el().querySelector('#ns-acceptable') as HTMLInputElement).value).toBe('85');
    expect((el().querySelector('#ns-acceptableWithWarnings') as HTMLInputElement).value).toBe('60');
    expect(credit().value).toBe('0.5');
  });

  it('marks the warning credit as required', () => {
    create(policy);
    expect(credit().closest('.row')?.querySelector('.req')?.textContent).toBe('*');
    expect(credit().getAttribute('aria-required')).toBe('true');
  });

  it('emits the whole policy on a change, and an emptied credit as NaN so the problem list can say so', () => {
    create(policy);
    const slider = el().querySelector('#ns-acceptable') as HTMLInputElement;
    slider.value = '90';
    slider.dispatchEvent(new Event('input'));
    credit().value = '';
    credit().dispatchEvent(new Event('input'));
    expect(emitted[0]).toEqual({ ...policy, thresholds: { acceptable: 90, acceptableWithWarnings: 60 } });
    expect(emitted[1].warningCredit).toBeNaN();
  });

  it('shows the problems it is given', () => {
    create(policy, ['Warning credit must be between 0 and 1']);
    expect(el().querySelector('.problem')?.textContent).toContain('Warning credit must be between 0 and 1');
  });
});
