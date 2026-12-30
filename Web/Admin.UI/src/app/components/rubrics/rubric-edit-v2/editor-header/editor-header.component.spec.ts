import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { EditorHeaderComponent } from './editor-header.component';

describe('EditorHeaderComponent', () => {
  const text = RUBRIC_V2_TEXT.header;
  let fixture: ComponentFixture<EditorHeaderComponent>;

  const heading = () => fixture.nativeElement.querySelector('h1') as HTMLElement;
  const show = (status: 'DRAFT' | 'PUBLISHED', id: string) => {
    fixture.componentRef.setInput('status', status);
    fixture.componentRef.setInput('heading', id);
    fixture.detectChanges();
  };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    fixture = TestBed.createComponent(EditorHeaderComponent);
    fixture.componentRef.setInput('menuSections', []);
  });

  it('shows the rubric id as a heading that cannot be edited, for a draft too', () => {
    show('DRAFT', 'lab-results-conformance');
    expect(heading().textContent?.trim()).toBe('lab-results-conformance');
    expect(fixture.nativeElement.querySelector('h1 input')).toBeNull();
  });

  it('shows the rubric id for a published version', () => {
    show('PUBLISHED', 'lab-results-conformance');
    expect(heading().textContent?.trim()).toBe('lab-results-conformance');
  });

  it('marks unsaved work by the status, and sets itself apart once the page scrolls under it', () => {
    show('DRAFT', 'lab-results-conformance');
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('.unsaved')).toBeNull();
    expect(host.classList).not.toContain('stuck');
    fixture.componentRef.setInput('unsaved', true);
    fixture.componentRef.setInput('stuck', true);
    fixture.detectChanges();
    expect(host.querySelector('.unsaved')?.textContent?.trim()).toBe(text.unsaved);
    expect(host.querySelector('.unsaved')?.getAttribute('role')).toBe('status');
    expect(host.classList).toContain('stuck');
  });

  it('says New rubric until an id is typed', () => {
    show('DRAFT', '');
    expect(heading().textContent?.trim()).toBe(text.newRubric);
    expect(heading().classList).toContain('is-placeholder');
  });
});
