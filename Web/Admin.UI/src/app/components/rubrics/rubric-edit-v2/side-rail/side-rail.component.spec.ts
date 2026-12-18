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
    expect((el().querySelector('.dry-run .btn') as HTMLButtonElement).disabled).toBeTrue();
  });

  it('says the dry run is out of date after an edit', () => {
    create({ status: 'DRAFT', readiness: draftReadiness, dirty: true, dryRunCompletedAt: '2026-12-15T10:00:00Z' });
    expect(el().textContent).toContain('Dry run is out of date');
    expect(el().textContent).toContain('Last run');
  });

  it('emits where to go when an item is clicked', () => {
    create({ status: 'DRAFT', readiness: draftReadiness });
    const targets: string[] = [];
    fixture.componentInstance.go.subscribe(target => targets.push(target));
    (el().querySelectorAll('.item')[1] as HTMLButtonElement).click();
    expect(targets).toEqual(['checks']);
  });

  it('shows a published version as done, without a dry-run button', () => {
    create({ status: 'PUBLISHED', readiness: draftReadiness.map(item => ({ ...item, ok: true })), dryRunCompletedAt: '2026-12-01T11:50:00Z' });
    expect(el().querySelector('.big')?.textContent).toContain('done · Published');
    expect(el().querySelector('.meta')?.textContent).not.toContain('to do');
    expect(el().querySelector('.dry-run .btn')).toBeNull();
  });

  it('asks to show the issues card from the issues item, and to check with the service', () => {
    create({ status: 'DRAFT', readiness: draftReadiness, issueCount: 1 });
    let shown = 0, checks = 0;
    fixture.componentInstance.showIssues.subscribe(() => shown++);
    fixture.componentInstance.validateDraft.subscribe(() => checks++);
    const items = el().querySelectorAll('.item');
    (items[items.length - 1] as HTMLButtonElement).click();
    (el().querySelector('.validate button') as HTMLButtonElement).click();
    expect(shown).toBe(1);
    expect(checks).toBe(1);
  });

  it('disables Check for problems while a check is in flight, and offers none on a locked version', () => {
    create({ status: 'DRAFT', readiness: draftReadiness, validating: true });
    const button = el().querySelector('.validate button') as HTMLButtonElement;
    expect(button.disabled).toBeTrue();
    expect(button.textContent?.trim()).toBe('Checking…');
    fixture.componentRef.setInput('status', 'PUBLISHED');
    fixture.detectChanges();
    expect(el().querySelector('.validate')).toBeNull();
  });
});
