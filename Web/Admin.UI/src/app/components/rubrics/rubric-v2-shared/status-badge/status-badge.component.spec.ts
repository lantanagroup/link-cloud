import { ComponentFixture, TestBed } from '@angular/core/testing';

import { RubricVersionStatus } from '../../../../interfaces/validation/rubric.interface';
import { StatusBadgeComponent } from './status-badge.component';

describe('StatusBadgeComponent', () => {
  let fixture: ComponentFixture<StatusBadgeComponent>;
  const pill = () => fixture.nativeElement.querySelector('app-status-pill') as HTMLElement;

  const render = (status: RubricVersionStatus) => {
    fixture = TestBed.createComponent(StatusBadgeComponent);
    fixture.componentRef.setInput('status', status);
    fixture.detectChanges();
  };

  it('shows a draft in the warning tone', () => {
    render('DRAFT');
    expect(pill().textContent).toBe('Draft');
    expect(pill().classList).toContain('tone-warning');
  });

  it('shows a published version in the success tone', () => {
    render('PUBLISHED');
    expect(pill().textContent).toBe('Published');
    expect(pill().classList).toContain('tone-success');
  });

  it('says only "Retired" for a retired version, never what it was retired from', () => {
    render('RETIRED');
    expect(pill().textContent).toBe('Retired');
    expect(pill().classList).toContain('tone-neutral');
  });
});
