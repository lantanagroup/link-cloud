import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';
import { EditorHeaderComponent } from './editor-header.component';

describe('EditorHeaderComponent', () => {
  const text = RUBRIC_V2_TEXT.header;
  let fixture: ComponentFixture<EditorHeaderComponent>;

  const titleBox = () => fixture.nativeElement.querySelector('.title-input') as HTMLInputElement;
  const hoverTitle = () => {
    titleBox().dispatchEvent(new MouseEvent('mouseenter'));
    return titleBox().getAttribute('title');
  };
  const show = (title: string) => {
    fixture.componentRef.setInput('title', title);
    fixture.detectChanges();
  };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    fixture = TestBed.createComponent(EditorHeaderComponent);
    fixture.componentRef.setInput('heading', 'lab-results-conformance');
    fixture.componentRef.setInput('status', 'DRAFT');
    fixture.componentRef.setInput('menuSections', []);
    fixture.componentRef.setInput('editable', true);
    fixture.componentRef.setInput('rubricId', 'lab-results-conformance');
    show('Lab results');
  });

  it('emits the title as it is typed', () => {
    const typed: string[] = [];
    fixture.componentInstance.titleChange.subscribe(title => typed.push(title));
    titleBox().value = 'Lab results v2';
    titleBox().dispatchEvent(new Event('input'));
    expect(typed).toEqual(['Lab results v2']);
  });

  it('hints how to rename while the title fits', () => {
    expect(hoverTitle()).toBe(text.renameHint);
  });

  it('shows the whole title on hover when the heading is too narrow for it', () => {
    titleBox().style.width = '60px';
    const long = 'Laboratory results conformance for every reporting facility and every submission period';
    show(long);
    expect(hoverTitle()).toBe(long);
  });

  it('shows the heading, not a box, when the version cannot be edited', () => {
    fixture.componentRef.setInput('editable', false);
    fixture.componentRef.setInput('status', 'PUBLISHED');
    fixture.detectChanges();
    expect(titleBox()).toBeNull();
    expect((fixture.nativeElement.querySelector('h1') as HTMLElement).textContent?.trim()).toBe('lab-results-conformance');
  });
});
