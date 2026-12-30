import { ComponentFixture, TestBed } from '@angular/core/testing';

import { IRubricScoringPolicy, IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import { SCORING_TYPES } from '../../scoring-types';
import { NumericScoringComponent } from './numeric-scoring.component';

describe('NumericScoringComponent', () => {
  let fixture: ComponentFixture<NumericScoringComponent>;
  let emitted: IRubricScoringPolicy[];
  const el = () => fixture.nativeElement as HTMLElement;
  const credit = () => el().querySelector('#ns-credit') as HTMLInputElement;

  const settings = {
    numericScoringDefaults: { acceptable: 90, acceptableWithWarnings: 70, warningCredit: 0.5, weight: 1 },
    numericRanges: {
      acceptable: { min: 2, max: 100, wholeNumber: true },
      acceptableWithWarnings: { min: 1, max: 100, wholeNumber: true },
      warningCredit: { min: 0, max: 1, wholeNumber: false, maxDecimals: 1 },
      weight: { min: 1, max: 100, wholeNumber: true }
    }
  } as IRubricSettings;

  function create(policy: IRubricScoringPolicy, problems: string[] = [], given: IRubricSettings | null = settings): void {
    fixture = TestBed.createComponent(NumericScoringComponent);
    fixture.componentRef.setInput('policy', policy);
    fixture.componentRef.setInput('settings', given);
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

  it('takes each field\'s range and step from the settings', () => {
    create(policy);
    const acceptable = el().querySelector('#ns-acceptable') as HTMLInputElement;
    const withWarnings = el().querySelector('#ns-acceptableWithWarnings') as HTMLInputElement;
    expect([acceptable.min, acceptable.max, acceptable.step]).toEqual(['2', '100', '1']);
    expect([withWarnings.min, withWarnings.max]).toEqual(['1', '100']);
    expect([credit().min, credit().max, credit().step]).toEqual(['0', '1', '0.1']);
  });

  it('shows the service\'s defaults where the policy gives none, and no limits without settings', () => {
    create({ type: SCORING_TYPES.checkScore });
    expect((el().querySelector('#ns-acceptable') as HTMLInputElement).value).toBe('90');
    expect(credit().value).toBe('0.5');
    create(policy, [], null);
    expect(credit().hasAttribute('min')).toBeFalse();
    expect((el().querySelector('#ns-acceptable') as HTMLInputElement).hasAttribute('min')).toBeFalse();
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
