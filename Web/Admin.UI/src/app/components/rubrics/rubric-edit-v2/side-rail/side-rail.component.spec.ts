import { ComponentFixture, TestBed } from '@angular/core/testing';

import { ReadinessItem } from '../state/rubric-editor.store';
import { SideRailComponent } from './side-rail.component';

describe('SideRailComponent', () => {
  let fixture: ComponentFixture<SideRailComponent>;
  const el = () => fixture.nativeElement as HTMLElement;
  const draftReadiness: ReadinessItem[] = [
    { key: 'dimensions', ok: true, target: 'overview' },
    { key: 'checks', ok: true, target: 'checks' },
    { key: 'dryRun', ok: false, target: 'dryRun' }
  ];

  function create(inputs: Record<string, unknown>): void {
    TestBed.configureTestingModule({ imports: [SideRailComponent] });
    fixture = TestBed.createComponent(SideRailComponent);
    Object.entries(inputs).forEach(([name, value]) => fixture.componentRef.setInput(name, value));
    fixture.detectChanges();
  }

  it('shows a draft\'s progress, what is left, and the issues to fix', () => {
    create({ status: 'DRAFT', readiness: draftReadiness, issueCount: 2, checkCount: 5 });
    expect(el().querySelector('.big')?.textContent).toContain('2 / 3');
    expect(el().querySelector('.big')?.textContent).toContain('ready to publish');
    expect(el().querySelectorAll('.segments i.on').length).toBe(2);
    expect(el().querySelector('.meta')?.textContent).toContain('2 to do');
    expect(el().textContent).toContain('2 validation issues to fix');
    expect(el().textContent).toContain("Run a dry run (it doesn't have to pass)");
    expect((el().querySelector('.dry-run .btn') as HTMLButtonElement).disabled).toBeFalse();
  });

  it('says the dry run is out of date after an edit', () => {
    create({ status: 'DRAFT', readiness: draftReadiness, dirty: true, dryRunCompletedAt: '2026-12-15T10:00:00Z' });
    expect(el().textContent).toContain('Dry run is out of date');
    expect(el().textContent).toContain('Last run');
  });

  it('opens the dry run, and asks to save first while there are unsaved edits', () => {
    create({ status: 'DRAFT', readiness: draftReadiness, canRun: false });
    const button = el().querySelector('.dry-run .btn') as HTMLButtonElement;
    expect(button.disabled).toBeTrue();
    expect(el().textContent).toContain('Save the draft first');
    let runs = 0;
    fixture.componentInstance.dryRun.subscribe(() => runs++);
    fixture.componentRef.setInput('canRun', true);
    fixture.detectChanges();
    button.click();
    expect(runs).toBe(1);
  });

  it('emits where to go when an item is clicked', () => {
    create({ status: 'DRAFT', readiness: draftReadiness });
    const targets: string[] = [];
    fixture.componentInstance.go.subscribe(target => targets.push(target));
    (el().querySelectorAll('.item')[1] as HTMLButtonElement).click();
    expect(targets).toEqual(['checks']);
  });

  it('the dry run item opens the dry run when it can run, and shows its card while there are unsaved edits', () => {
    create({ status: 'DRAFT', readiness: draftReadiness, canRun: true });
    const targets: string[] = [];
    let runs = 0;
    fixture.componentInstance.go.subscribe(target => targets.push(target));
    fixture.componentInstance.dryRun.subscribe(() => runs++);
    const dryRunItem = () => el().querySelectorAll('.item')[2] as HTMLButtonElement;
    dryRunItem().click();
    expect(runs).toBe(1);
    expect(targets).toEqual([]);

    fixture.componentRef.setInput('canRun', false);
    fixture.detectChanges();
    dryRunItem().click();
    expect(runs).withContext('a dry run runs the saved version').toBe(1);
    expect(targets).toEqual(['dryRun']);
    expect(document.activeElement).withContext('the reason it can\'t run is pointed at').toBe(el().querySelector('#dry-run-why'));
  });

  it('shows a published version as done, with Dry run again', () => {
    create({ status: 'PUBLISHED', readiness: draftReadiness.map(item => ({ ...item, ok: true })), dryRunCompletedAt: '2026-12-01T11:50:00Z' });
    expect(el().querySelector('.big')?.textContent).toContain('done · Published');
    expect(el().querySelector('.meta')?.textContent).not.toContain('to do');
    expect(el().querySelector('.dry-run .btn')?.textContent).toContain('Dry run again');
  });

  it('asks to show the issues card from the issues item', () => {
    create({ status: 'DRAFT', readiness: draftReadiness, issueCount: 1 });
    let shown = 0;
    fixture.componentInstance.showIssues.subscribe(() => shown++);
    const items = el().querySelectorAll('.item');
    (items[items.length - 1] as HTMLButtonElement).click();
    expect(shown).toBe(1);
  });
});
