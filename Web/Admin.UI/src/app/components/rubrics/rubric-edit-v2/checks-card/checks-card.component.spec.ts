import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { of } from 'rxjs';

import { IRubricCheck, IRubricDefinition } from '../../../../interfaces/validation/rubric.interface';
import { ChecksCardComponent } from './checks-card.component';
import { tooltipOf } from '../../../core/tooltip/tooltip.testing';

describe('ChecksCardComponent', () => {
  let fixture: ComponentFixture<ChecksCardComponent>;
  let emitted: IRubricDefinition[];
  let confirm: boolean;
  let toasts: string[];
  const el = () => fixture.nativeElement as HTMLElement;
  const last = () => emitted[emitted.length - 1];
  const rows = () => Array.from(el().querySelectorAll('.ck')) as HTMLElement[];
  const button = (text: string) => (Array.from(el().querySelectorAll('button')) as HTMLButtonElement[]).find(b => b.textContent?.trim() === text)!;
  const typeInto = (selector: string, value: string) => {
    const box = el().querySelector(selector) as HTMLInputElement | HTMLTextAreaElement;
    box.value = value;
    box.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };

  const check = (id: string, extra: Partial<IRubricCheck> = {}): IRubricCheck =>
    ({ id, type: 'FHIRPATH', dimension: 'PLAUSIBILITY', severityOverride: 'ERROR', parameters: { expression: 'true' }, ...extra });
  const definition: IRubricDefinition = {
    id: 'a.b', semver: '1.0.0', dimensions: ['COMPLETENESS', 'PLAUSIBILITY'],
    scoringPolicy: { type: 'piqi-check-status', rollup: 'worst-of' },
    checks: [check('first'), check('second', { severityOverride: 'WARNING' }), check('third', { enabled: false })]
  };

  function create(readOnly = false): void {
    confirm = true;
    toasts = [];
    TestBed.configureTestingModule({
      imports: [ChecksCardComponent],
      providers: [
        provideNoopAnimations(),
        { provide: MatDialog, useValue: { open: () => ({ afterClosed: () => of(confirm) }) } },
        { provide: MatSnackBar, useValue: { open: (message: string) => toasts.push(message) } }
      ]
    });
    fixture = TestBed.createComponent(ChecksCardComponent);
    fixture.componentRef.setInput('definition', definition);
    fixture.componentRef.setInput('readOnly', readOnly);
    emitted = [];
    fixture.componentInstance.definitionChange.subscribe(value => {
      emitted.push(value);
      fixture.componentRef.setInput('definition', value);
    });
    fixture.detectChanges();
  }

  function open(row: number): void {
    (rows()[row].querySelector('.tog') as HTMLButtonElement).click();
    fixture.detectChanges();
  }

  it('lists the checks in order, with what is turned on', () => {
    create();
    expect(rows().map(row => row.querySelector('.name')?.textContent?.trim())).toEqual(['first', 'second', 'third']);
    expect(rows()[2].querySelector('.off')).not.toBeNull();
    expect(el().querySelector('.sev-line')?.textContent).toContain('1 error');
    expect(el().querySelector('.sev-line')?.textContent).toContain('1 warning');
  });

  it('opens a check on its own copy; Save check puts it into the draft and keeps it open', () => {
    create();
    open(0);
    expect(button('Save check').disabled).toBeTrue();
    typeInto('#ck0-id', 'renamed');
    expect(emitted.length).toBe(0);
    expect(button('Save check').disabled).toBeFalse();

    button('Save check').click();
    fixture.detectChanges();
    expect(last().checks.map(c => c.id)).toEqual(['renamed', 'second', 'third']);
    expect(rows()[0].classList).toContain('open');
    expect(toasts).toEqual(['Saved renamed']);
  });

  it('Save check keeps the same row on screen and puts focus on it, so nothing seems to collapse or jump', async () => {
    create();
    open(1);
    const row = rows()[1];
    typeInto('#ck1-id', 'renamed');
    button('Save check').click();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(rows()[1]).withContext('the row is not built again').toBe(row);
    expect(row.classList).toContain('open');
    expect(document.activeElement).toBe(row.querySelector('.tog'));
  });

  it('a saved new check takes its place in the list with focus on its row', async () => {
    create();
    button('+ Add a check').click();
    fixture.detectChanges();
    typeInto('#ckn3-id', 'fourth');
    typeInto('#ckn3-expression', 'Patient.active');
    button('Save check').click();
    fixture.detectChanges();
    await fixture.whenStable();

    const saved = el().querySelector('[data-check-index="3"]') as HTMLElement;
    expect(saved.classList).toContain('open');
    expect(el().querySelector('[data-new-key]')).toBeNull();
    expect(document.activeElement).toBe(saved.querySelector('.tog'));
  });

  it('Cancel drops the copy; collapsing keeps it and says so', () => {
    create();
    open(1);
    typeInto('#ck1-id', 'changed');
    open(1); // collapse
    expect(rows()[1].querySelector('.unsaved')?.textContent).toContain('Unsaved changes');
    expect(rows()[1].querySelector('.name')?.textContent?.trim()).toBe('second');

    open(1);
    expect((el().querySelector('#ck1-id') as HTMLInputElement).value).toBe('changed');
    button('Cancel').click();
    fixture.detectChanges();
    expect(rows()[1].classList).not.toContain('open');
    expect(rows()[1].querySelector('.unsaved')).toBeNull();
    expect(emitted.length).toBe(0);
  });

  it('counts the open forms whose edits are not in the draft yet', () => {
    create();
    open(0);
    expect(fixture.componentInstance.unsavedChecks()).withContext('opened, not edited').toBe(0);
    typeInto('#ck0-id', 'renamed');
    open(1);
    typeInto('#ck1-id', 'changed');
    expect(fixture.componentInstance.unsavedChecks()).toBe(2);

    button('Save check').click(); // the first form's Save check
    fixture.detectChanges();
    expect(fixture.componentInstance.unsavedChecks()).toBe(1);
  });

  it('will not save a copy with a duplicate id, and says why', () => {
    create();
    open(0);
    typeInto('#ck0-id', 'second');
    button('Save check').click();
    fixture.detectChanges();
    expect(emitted.length).toBe(0);
    const message = 'Check id must be different. "second" is already used by check #2';
    expect(el().textContent?.split(message).length).withContext('shown once').toBe(2);
    expect(toasts).toEqual(['Check id must be different']);
  });

  it('adds a new check after the others once it is filled in', async () => {
    create();
    button('+ Add a check').click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(rows().length).toBe(4);
    expect(document.activeElement?.id).withContext('focus in the new check\'s first field, its id').toBe('ckn3-id');
    typeInto('#ckn3-id', 'fourth');
    typeInto('#ckn3-expression', 'Patient.active');
    button('Save check').click();
    fixture.detectChanges();
    expect(last().checks.map(c => c.id)).toEqual(['first', 'second', 'third', 'fourth']);
    expect(last().checks[3].parameters?.expression).toBe('Patient.active');
  });

  it('stops adding and duplicating at the service\'s check limit, and has none without its settings', () => {
    create();
    const add = () => el().querySelector('button.add') as HTMLButtonElement;
    expect(add().disabled).withContext('no settings: no limit of its own').toBeFalse();
    fixture.componentRef.setInput('settings', { maxChecks: 3 });
    fixture.detectChanges();
    expect(add().disabled).toBeTrue();
    expect(add().textContent).toContain('Limit of 3 checks reached');
    const dup = rows()[0].querySelector('[aria-label="Duplicate first"]') as HTMLButtonElement;
    expect(dup.disabled).toBeTrue();
    expect(tooltipOf(dup)).withContext('says why it is off').toBe('Limit of 3 checks reached. Delete a check to duplicate this one.');
    fixture.componentRef.setInput('settings', { maxChecks: 4 });
    fixture.detectChanges();
    expect(add().disabled).toBeFalse();
    expect(add().textContent).toContain('+ Add a check');
    expect(tooltipOf(rows()[0].querySelector('[aria-label="Duplicate first"]')!)).toBe('Duplicate first');
  });

  it('duplicates a check after itself', () => {
    create();
    (rows()[0].querySelector('[aria-label="Duplicate first"]') as HTMLButtonElement).click();
    expect(last().checks.map(c => c.id)).toEqual(['first', 'first-copy', 'second', 'third']);
    expect(toasts).toEqual(['Duplicated. Give the copy its own check id if you change it.']);
  });

  it('removes one check, or the selected ones, after asking', () => {
    create();
    (rows()[0].querySelector('[aria-label="Remove first"]') as HTMLButtonElement).click();
    expect(last().checks.map(c => c.id)).toEqual(['second', 'third']);

    fixture.detectChanges();
    button('Select all').click();
    fixture.detectChanges();
    expect(el().querySelectorAll('.moves').length).withContext('a draft keeps the row actions\' space on every row').toBe(2);
    expect(button('Delete (2)').disabled).toBeFalse();
    confirm = false;
    button('Delete (2)').click();
    expect(last().checks.length).toBe(2);
    confirm = true;
    button('Delete (2)').click();
    expect(last().checks).toEqual([]);
    expect(toasts).toEqual(['Removed first', 'Removed 2 checks']);
  });

  it('Select all deletes every saved check and keeps a new check not saved yet, which has no box to tick', () => {
    create();
    button('+ Add a check').click();
    fixture.detectChanges();
    button('Select all').click();
    fixture.detectChanges();
    expect(button('Delete (3)').disabled).toBeFalse();
    button('Delete (3)').click();
    fixture.detectChanges();
    expect(last().checks).toEqual([]);
    expect(rows().length).withContext('the open new check').toBe(1);
    expect(el().querySelector('.empty')).toBeNull();
    expect(toasts).toEqual(['Removed 3 checks']);
  });

  it('counts only the ticked checks: ticking every box one by one is the same as Select all', () => {
    create();
    button('+ Add a check').click();
    fixture.detectChanges();
    rows().slice(0, 3).forEach(row => (row.querySelector('.sel') as HTMLInputElement).click());
    fixture.detectChanges();
    expect(button('Delete (3)')).toBeTruthy();
    expect(button('Deselect all')).toBeTruthy();
  });

  it('deleting some checks keeps a new check not saved yet', () => {
    create();
    button('+ Add a check').click();
    fixture.detectChanges();
    (rows()[0].querySelector('.sel') as HTMLInputElement).click();
    fixture.detectChanges();
    button('Delete (1)').click();
    fixture.detectChanges();
    expect(last().checks.map(c => c.id)).toEqual(['second', 'third']);
    expect(rows().length).toBe(3);
  });

  it('shows a locked version\'s checks disabled, with Close and no editing actions', () => {
    create(true);
    expect(el().querySelector('.add')).toBeNull();
    expect(el().querySelector('[aria-label="Remove first"]')).toBeNull();
    expect(el().querySelector('.moves')).withContext('no empty space kept for the row actions').toBeNull();
    open(0);
    expect((el().querySelector('#ck0-id') as HTMLInputElement).disabled).toBeTrue();
    expect(button('Close')).toBeTruthy();
    expect(button('Save check')).toBeUndefined();
  });

  it('expands and collapses every check', () => {
    create();
    button('Expand all').click();
    fixture.detectChanges();
    expect(rows().every(row => row.classList.contains('open'))).toBeTrue();
    button('Collapse all').click();
    fixture.detectChanges();
    expect(rows().some(row => row.classList.contains('open'))).toBeFalse();
  });

  it('ticking a check selects it without touching the draft, and every tick shows Deselect all', () => {
    create();
    rows().forEach(row => (row.querySelector('.sel') as HTMLInputElement).click());
    fixture.detectChanges();
    expect(emitted.length).toBe(0);
    expect(button('Deselect all')).toBeTruthy();
    expect(button('Delete (3)').disabled).toBeFalse();
  });

  it('Test check tries the saved check, and waits while its form has edits not saved', () => {
    create();
    const tested: IRubricCheck[][] = [];
    fixture.componentInstance.test.subscribe(checks => tested.push(checks));
    open(0);
    const testCheck = () => rows()[0].querySelector('.btn.test') as HTMLButtonElement;
    expect(testCheck().disabled).toBeFalse();
    testCheck().click();
    expect(tested).toEqual([[definition.checks[0]]]);

    typeInto('#ck0-id', 'renamed');
    expect(testCheck().disabled).toBeTrue();
    expect(tooltipOf(testCheck())).toBe('Save the check first');

    button('Save check').click();
    fixture.detectChanges();
    expect(testCheck().disabled).toBeFalse();
  });

  it('Test checks waits while a selected check has edits not saved, and says why', () => {
    create();
    const tested: IRubricCheck[][] = [];
    fixture.componentInstance.test.subscribe(checks => tested.push(checks));
    const testChecks = () => el().querySelector('.btn-test') as HTMLButtonElement;
    (rows()[0].querySelector('.sel') as HTMLInputElement).click();
    fixture.detectChanges();
    expect(testChecks().disabled).toBeFalse();

    open(1);
    typeInto('#ck1-id', 'renamed');
    expect(testChecks().disabled).withContext('an unselected check being edited does not matter').toBeFalse();

    open(0);
    typeInto('#ck0-id', 'renamed-too');
    expect(testChecks().disabled).toBeTrue();
    expect(tooltipOf(testChecks())).toBe('Save or cancel your edits to the selected checks first');

    button('Cancel').click();
    fixture.detectChanges();
    expect(testChecks().disabled).toBeFalse();
    testChecks().click();
    expect(tested.length).toBe(1);
  });

  describe('search', () => {
    const search = (value: string) => {
      if (!el().querySelector('.search-popover__panel')) {
        (el().querySelector('.search-popover__toggle') as HTMLButtonElement).click();
        fixture.detectChanges();
      }
      typeInto('.search-popover__panel input', value);
    };
    const shownIds = () => rows().map(row => row.getAttribute('data-check-index'));

    beforeEach(() => {
      create();
      fixture.componentRef.setInput('definition', {
        ...definition, checks: [check('first'), check('second', { severityOverride: 'WARNING', parameters: { expression: 'Patient.birthDate.exists()' } }), check('third')]
      });
      fixture.detectChanges();
    });

    it('keeps the checks whose id matches, whatever the case, and nothing else', () => {
      (el().querySelector('.search-popover__toggle') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect((el().querySelector('.search-popover__panel input') as HTMLInputElement).placeholder).toBe('Search by check id');
      expect(el().querySelector('.search-popover__meta')?.textContent).toContain('Type to filter the checks');
      search('SECOND');
      expect(shownIds()).toEqual(['1']);
      search('ir');
      expect(shownIds()).toEqual(['0', '2']);
      expect(el().querySelector('.search-popover__meta')?.textContent).toContain('2 checks match');
      search('warning'); // its severity, not its id
      expect(rows().length).toBe(0);
      search('birthdate'); // its settings, not its id
      expect(rows().length).toBe(0);
      expect(emitted.length).toBe(0);
    });

    it('says when nothing matches, with a way to clear the search', () => {
      search('nothing-like-this');
      expect(rows().length).toBe(0);
      expect(el().querySelector('.empty')?.textContent).toContain('No checks match "nothing-like-this".');
      (el().querySelector('.empty button') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(rows().length).toBe(3);
    });

    it('turns off reordering while searching, and says so', () => {
      expect(el().querySelectorAll('.grip').length).withContext('grips before searching').toBe(3);
      search('first');
      expect(el().querySelector('.search-note')?.textContent).toContain('Clear the search to reorder checks.');
      expect(el().querySelector('.grip')).withContext('no grip while dragging is off').toBeNull();
      expect(el().querySelector('rb-check-row.draggable')).toBeNull();
      search('');
      expect(el().querySelector('.search-note')).toBeNull();
      expect(el().querySelectorAll('.grip').length).toBe(3);
    });

    it('selects, deletes and expands only the checks it shows', () => {
      search('second');
      button('Select all').click();
      fixture.detectChanges();
      button('Delete (1)').click();
      expect(last().checks.map(c => c.id)).toEqual(['first', 'third']);

      search('third');
      button('Expand all').click();
      search('');
      expect(rows().map(row => row.classList.contains('open'))).toEqual([false, true]);
    });
  });
});
