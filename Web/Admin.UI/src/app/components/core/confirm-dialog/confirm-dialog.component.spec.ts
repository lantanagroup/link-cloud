import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialog, MatDialogRef } from '@angular/material/dialog';
import { of } from 'rxjs';

import { ConfirmDialogComponent, openConfirm } from './confirm-dialog.component';

describe('ConfirmDialogComponent', () => {
  function create(close: jasmine.Spy) {
    TestBed.configureTestingModule({
      imports: [ConfirmDialogComponent],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: { title: 'Delete this check?', subject: 'c1', message: 'will be removed.', confirmText: 'Delete check', tone: 'danger' } },
        { provide: MatDialogRef, useValue: { close } }
      ]
    });
    const fixture = TestBed.createComponent(ConfirmDialogComponent);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('says what it is about, in bold, and closes with the answer', () => {
    const close = jasmine.createSpy('close');
    const el = create(close);
    expect(el.querySelector('h2')?.textContent).toBe('Delete this check?');
    expect(el.querySelector('b')?.textContent).toBe('c1');
    expect(el.querySelector('p')?.textContent).toBe('c1 will be removed.');
    const [cancel, confirm] = Array.from(el.querySelectorAll('button')) as HTMLButtonElement[];
    expect(confirm.classList).toContain('danger');
    cancel.click();
    confirm.click();
    expect(close.calls.allArgs()).toEqual([[false], [true]]);
  });

  it('answers false when dismissed', done => {
    const dialog = { open: () => ({ afterClosed: () => of(undefined) }) } as unknown as MatDialog;
    openConfirm(dialog, { title: 't', message: 'm', confirmText: 'ok' }).subscribe(answer => {
      expect(answer).toBeFalse();
      done();
    });
  });
});
