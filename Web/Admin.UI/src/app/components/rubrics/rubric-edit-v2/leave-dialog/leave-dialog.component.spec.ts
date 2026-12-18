import { fakeAsync, TestBed, tick } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { LeaveChoice, LeaveDialogData, openLeaveDialog } from './leave-dialog.component';

describe('LeaveDialogComponent', () => {
  let dialog: MatDialog;
  const panel = () => document.querySelector('rb-leave-dialog') as HTMLElement;
  const buttons = () => Array.from(panel().querySelectorAll('button')).map(b => b.textContent?.trim());
  const click = (label: string) => (Array.from(panel().querySelectorAll('button')).find(b => b.textContent?.trim() === label) as HTMLButtonElement).click();

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideNoopAnimations()] });
    dialog = TestBed.inject(MatDialog);
  });
  afterEach(() => dialog.closeAll());

  function open(data: LeaveDialogData): { choice?: LeaveChoice } {
    const result: { choice?: LeaveChoice } = {};
    openLeaveDialog(dialog, data).subscribe(choice => result.choice = choice);
    TestBed.tick();
    return result;
  }

  it('offers Discard changes and Save changes when the draft can be saved', fakeAsync(() => {
    const result = open({ canSave: true, unsavedChecks: 0 });
    expect(panel().textContent).toContain('You have unsaved changes');
    expect(panel().textContent).toContain('Save your changes to this draft, or discard them.');
    expect(buttons()).toEqual(['Discard changes', 'Save changes']);
    click('Save changes');
    tick(500);
    expect(result.choice).toBe('save');
  }));

  it('offers Keep editing and Discard changes when only check forms hold edits, and warns about them', fakeAsync(() => {
    const result = open({ canSave: false, unsavedChecks: 2 });
    expect(buttons()).toEqual(['Keep editing', 'Discard changes']);
    expect(panel().textContent).toContain("2 checks you're editing have changes that aren't in the draft yet");
    click('Discard changes');
    tick(500);
    expect(result.choice).toBe('discard');
  }));

  it('counts closing it as staying', fakeAsync(() => {
    const result = open({ canSave: true, unsavedChecks: 0 });
    dialog.closeAll();
    tick(500);
    expect(result.choice).toBe('stay');
  }));
});
