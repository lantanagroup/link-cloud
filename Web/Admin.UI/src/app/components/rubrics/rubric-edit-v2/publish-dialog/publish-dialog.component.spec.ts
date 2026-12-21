import { fakeAsync, TestBed, tick } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { openPublishDialog, PublishDialogData } from './publish-dialog.component';

describe('PublishDialogComponent', () => {
  let dialog: MatDialog;
  const panel = () => document.querySelector('rb-publish-dialog') as HTMLElement;
  const button = (selector: string) => panel().querySelector(selector) as HTMLButtonElement;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideNoopAnimations()] });
    dialog = TestBed.inject(MatDialog);
  });
  afterEach(() => dialog.closeAll());

  function open(data: PublishDialogData): { confirmed?: boolean } {
    const result: { confirmed?: boolean } = {};
    openPublishDialog(dialog, data).subscribe(confirmed => result.confirmed = confirmed);
    TestBed.tick();
    return result;
  }

  it('says the version is locked once published, and any warning', fakeAsync(() => {
    open({ semver: '1.2.0', warnings: ['The reporting pipeline validates patient data against this rubric.'] });
    const text = panel().textContent ?? '';
    expect(text).toContain('Publish v1.2.0?');
    expect(text).toContain('Once published this version is locked: it can be retired, but never edited again.');
    expect(text).toContain('The reporting pipeline validates patient data against this rubric.');
    tick(500);
  }));

  it('answers true for Publish', fakeAsync(() => {
    const result = open({ semver: '1.2.0', warnings: [] });
    button('.confirm').click();
    tick(500);
    expect(result.confirmed).toBeTrue();
  }));

  it('answers false for Cancel, and when closed without choosing', fakeAsync(() => {
    const cancelled = open({ semver: '1.2.0', warnings: [] });
    button('.cancel').click();
    tick(500);
    expect(cancelled.confirmed).toBeFalse();

    const dismissed = open({ semver: '1.2.0', warnings: [] });
    dialog.closeAll();
    tick(500);
    expect(dismissed.confirmed).toBeFalse();
  }));
});
