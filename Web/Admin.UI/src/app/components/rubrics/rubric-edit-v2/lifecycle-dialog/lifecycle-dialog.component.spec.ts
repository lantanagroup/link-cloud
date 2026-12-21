import { fakeAsync, TestBed, tick } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { LifecycleDialogData, openLifecycleDialog } from './lifecycle-dialog.component';

describe('LifecycleDialogComponent', () => {
  let dialog: MatDialog;
  const panel = () => document.querySelector('rb-lifecycle-dialog') as HTMLElement;
  const button = (selector: string) => panel().querySelector(selector) as HTMLButtonElement;
  const data = (more: Partial<LifecycleDialogData> = {}): LifecycleDialogData => ({
    title: 'Retire v1.1.0?', message: 'It stops being used for new validation runs and is kept for the record.',
    warnings: [], confirm: 'Retire', ...more
  });

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideNoopAnimations()] });
    dialog = TestBed.inject(MatDialog);
  });
  afterEach(() => dialog.closeAll());

  function open(value: LifecycleDialogData): { confirmed?: boolean } {
    const result: { confirmed?: boolean } = {};
    openLifecycleDialog(dialog, value).subscribe(confirmed => result.confirmed = confirmed);
    TestBed.tick();
    return result;
  }

  it('shows the title, what it does, any warning, and the action on its button', fakeAsync(() => {
    open(data({ warnings: ['Your unsaved changes to this draft will be lost.'] }));
    const text = panel().textContent ?? '';
    expect(text).toContain('Retire v1.1.0?');
    expect(text).toContain('It stops being used for new validation runs and is kept for the record.');
    expect(text).toContain('Your unsaved changes to this draft will be lost.');
    expect(button('.confirm').textContent?.trim()).toBe('Retire');
    tick(500);
  }));

  it('answers true for the confirm button', fakeAsync(() => {
    const result = open(data());
    button('.confirm').click();
    tick(500);
    expect(result.confirmed).toBeTrue();
  }));

  it('answers false for Cancel, and when closed without choosing', fakeAsync(() => {
    const cancelled = open(data());
    button('.cancel').click();
    tick(500);
    expect(cancelled.confirmed).toBeFalse();

    const dismissed = open(data());
    dialog.closeAll();
    tick(500);
    expect(dismissed.confirmed).toBeFalse();
  }));

  it('keeps the button disabled until the rubric id is typed, when asked for', fakeAsync(() => {
    const result = open(data({ typeToConfirm: 'piqi.core' }));
    expect(panel().textContent).toContain('Type piqi.core to confirm');
    expect(button('.confirm').disabled).toBeTrue();

    const input = panel().querySelector('#lc-confirm') as HTMLInputElement;
    input.value = 'piqi.cor';
    input.dispatchEvent(new Event('input'));
    TestBed.tick();
    expect(button('.confirm').disabled).toBeTrue();

    input.value = 'piqi.core';
    input.dispatchEvent(new Event('input'));
    TestBed.tick();
    expect(button('.confirm').disabled).toBeFalse();
    button('.confirm').click();
    tick(500);
    expect(result.confirmed).toBeTrue();
  }));
});
