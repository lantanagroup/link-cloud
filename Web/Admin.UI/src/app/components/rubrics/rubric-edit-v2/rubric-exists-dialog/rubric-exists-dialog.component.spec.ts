import { fakeAsync, TestBed, tick } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { openRubricExists, RubricExistsChoice } from './rubric-exists-dialog.component';

describe('RubricExistsDialogComponent', () => {
  let dialog: MatDialog;
  const panel = () => document.querySelector('rb-rubric-exists-dialog') as HTMLElement;
  const button = (label: string) => Array.from(panel().querySelectorAll('button'))
    .find(b => b.textContent?.trim() === label) as HTMLButtonElement;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideNoopAnimations()] });
    dialog = TestBed.inject(MatDialog);
  });
  afterEach(() => dialog.closeAll());

  function open(): { choice?: RubricExistsChoice } {
    const result: { choice?: RubricExistsChoice } = {};
    openRubricExists(dialog, { id: 'piqi.patient' }).subscribe(choice => result.choice = choice);
    TestBed.tick();
    return result;
  }

  it('names the taken id in bold, so it stands out', fakeAsync(() => {
    open();
    expect(panel().textContent).toContain('A rubric with the id piqi.patient is already registered, so a new rubric needs another id.');
    expect(panel().querySelector('strong')?.textContent).toBe('piqi.patient');
  }));

  it('answers the choice made', fakeAsync(() => {
    const result = open();
    button('Create new version').click();
    tick(500);
    expect(result.choice).toBe('new-version');
  }));

  it('starts on Continue with a new rubric, and closing it (Esc, clicking outside) answers continue', fakeAsync(() => {
    const result = open();
    tick(500);
    expect(document.activeElement).toBe(button('Continue with a new rubric'));

    dialog.closeAll();
    tick(500);
    expect(result.choice).toBe('continue');
  }));
});
