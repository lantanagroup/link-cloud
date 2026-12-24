import { ComponentFixture, TestBed } from '@angular/core/testing';

import { RubricVersionStatus } from '../../../../interfaces/validation/rubric.interface';
import { StatusBadgeComponent } from './status-badge.component';

describe('StatusBadgeComponent', () => {
  let fixture: ComponentFixture<StatusBadgeComponent>;
  const pill = () => fixture.nativeElement.querySelector('app-status-pill') as HTMLElement;

  const render = (status: RubricVersionStatus, publishedAt?: string) => {
    fixture = TestBed.createComponent(StatusBadgeComponent);
    fixture.componentRef.setInput('status', status);
    fixture.componentRef.setInput('publishedAt', publishedAt);
    fixture.detectChanges();
  };

  it('shows a draft in the warning tone', () => {
    render('DRAFT');
    expect(pill().textContent).toBe('Draft');
    expect(pill().classList).toContain('tone-warning');
  });

  it('shows a published version in the success tone', () => {
    render('PUBLISHED', '2026-12-01');
    expect(pill().textContent).toBe('Published');
    expect(pill().classList).toContain('tone-success');
  });

  it('says a retired version was published, when it was', () => {
    render('RETIRED', '2026-12-01');
    expect(pill().textContent).toBe('Retired · was published');
    expect(pill().classList).toContain('tone-neutral');
  });

  it('says a retired version was a draft, when it never was published', () => {
    render('RETIRED');
    expect(pill().textContent).toBe('Retired · was draft');
  });

  it('says only "Retired" when brief', () => {
    render('RETIRED', '2026-12-01');
    fixture.componentRef.setInput('brief', true);
    fixture.detectChanges();

    expect(pill().textContent).toBe('Retired');
  });

  it('takes what a retired version was retired from, when that is what the caller knows', () => {
    render('RETIRED');
    fixture.componentRef.setInput('retiredFrom', 'PUBLISHED');
    fixture.detectChanges();
    expect(pill().textContent).toBe('Retired · was published');
    fixture.componentRef.setInput('retiredFrom', 'DRAFT');
    fixture.detectChanges();
    expect(pill().textContent).toBe('Retired · was draft');
  });
});
