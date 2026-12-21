import { ComponentFixture, TestBed } from '@angular/core/testing';

import { IRubricCheck } from '../../../../interfaces/validation/rubric.interface';
import { RubricIssue } from '../../rubric-draft';
import { IssuesCardComponent, issueWhere } from './issues-card.component';

describe('IssuesCardComponent', () => {
  const checks = [{ id: 'birthdate-present' }, { id: '' }] as IRubricCheck[];
  const issues: RubricIssue[] = [
    { path: 'dimensions', field: 'dimensions', message: 'Select at least one dimension' },
    { path: 'checks[birthdate-present].parameters.expression', field: 'parameters.expression', checkIndex: 0, message: 'Expression is required' }
  ];
  let fixture: ComponentFixture<IssuesCardComponent>;
  const el = () => fixture.nativeElement as HTMLElement;

  beforeEach(() => {
    fixture = TestBed.createComponent(IssuesCardComponent);
    fixture.componentRef.setInput('issues', issues);
    fixture.componentRef.setInput('checks', checks);
    fixture.detectChanges();
  });

  it('counts the issues and says where each one is', () => {
    expect(el().querySelector('h2')?.textContent).toBe('2 issues to fix');
    const rows = Array.from(el().querySelectorAll('.item')).map(row => row.querySelector('.where')?.textContent);
    expect(rows).toEqual(['Dimensions', 'Check #1 · birthdate-present']);
  });

  it('emits the issue on Go to, and hide on Hide', () => {
    const goTo: RubricIssue[] = [];
    let hidden = false;
    fixture.componentInstance.goTo.subscribe(issue => goTo.push(issue));
    fixture.componentInstance.hide.subscribe(() => hidden = true);
    (el().querySelectorAll('.item button')[1] as HTMLButtonElement).click();
    (el().querySelector('.card-eyebrow button') as HTMLButtonElement).click();
    expect(goTo).toEqual([issues[1]]);
    expect(hidden).toBeTrue();
  });

  it('names every section of the form, and falls back to the service\'s path', () => {
    const where = (field: string, path = field) => issueWhere({ path, field, message: '' }, checks);
    expect(where('applicableContext.fhirResources')).toBe('Applies to');
    expect(where('applicableContext.workflowTags')).toBe('Tags');
    expect(where('scoringPolicy.rollup')).toBe('Scoring');
    expect(where('', 'somethingNew')).toBe('somethingNew');
    expect(where('', '')).toBe('Rubric');
    expect(issueWhere({ path: 'checks[1]', field: 'id', checkIndex: 1, message: '' }, checks)).toBe('Check #2');
  });
});
