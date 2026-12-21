import { ComponentFixture, TestBed } from '@angular/core/testing';

import { StatusPillComponent } from './status-pill.component';

describe('StatusPillComponent', () => {
  let fixture: ComponentFixture<StatusPillComponent>;
  const host = () => fixture.nativeElement as HTMLElement;

  beforeEach(() => {
    fixture = TestBed.createComponent(StatusPillComponent);
    fixture.componentRef.setInput('label', 'Published');
    fixture.detectChanges();
  });

  it('shows the label, in the neutral tone by default', () => {
    expect(host().textContent).toBe('Published');
    expect(host().classList).toContain('tone-neutral');
  });

  it('takes the tone as a class', () => {
    fixture.componentRef.setInput('tone', 'success');
    fixture.detectChanges();
    expect(host().classList).toContain('tone-success');
    expect(host().classList).not.toContain('tone-neutral');
  });

  it('adds the detail after the label, in lighter text', () => {
    fixture.componentRef.setInput('label', 'Retired');
    fixture.componentRef.setInput('detail', 'was published');
    fixture.detectChanges();
    expect(host().textContent).toBe('Retired · was published');
    expect(host().querySelector('.detail')?.textContent).toBe(' · was published');
  });
});
