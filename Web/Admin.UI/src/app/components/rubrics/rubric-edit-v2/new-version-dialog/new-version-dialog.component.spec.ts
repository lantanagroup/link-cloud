import { fakeAsync, TestBed, tick } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { FakeRubricEditorApi } from '../data/fake-rubric-editor-api';
import { RUBRIC_EDITOR_API } from '../data/rubric-editor-api';
import { openNewVersion } from './new-version-dialog.component';

describe('NewVersionDialogComponent', () => {
  let dialog: MatDialog;
  let api: FakeRubricEditorApi;
  const panel = () => document.querySelector('rb-new-version-dialog') as HTMLElement;
  const box = () => panel().querySelector('#nv-semver') as HTMLInputElement;
  const createButton = () => panel().querySelector('.create') as HTMLButtonElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideNoopAnimations(), { provide: RUBRIC_EDITOR_API, useExisting: FakeRubricEditorApi }]
    });
    dialog = TestBed.inject(MatDialog);
    api = TestBed.inject(FakeRubricEditorApi);
  });
  afterEach(() => dialog.closeAll());

  /** Opens the popup for piqi.patient (1.0.0, 1.1.0 and 1.2.0 exist), copying 1.1.0. */
  function open(): { created?: string | null } {
    const result: { created?: string | null } = {};
    openNewVersion(dialog, { rubricId: 'piqi.patient', name: 'Patient demographics', fromSemver: '1.1.0', suggestedSemver: '1.2.1' })
      .subscribe(created => result.created = created ?? null);
    TestBed.tick();
    return result;
  }
  function type(value: string): void {
    box().value = value;
    box().dispatchEvent(new Event('input'));
    box().dispatchEvent(new Event('blur'));
    tick(300);
    TestBed.tick();
  }

  it('offers the next free version, and Create draft registers a copy under it', fakeAsync(() => {
    spyOn(api, 'saveDraft').and.callThrough();
    const result = open();
    expect(panel().textContent).toContain('New version of Patient demographics');
    expect(panel().textContent).toContain('Starts as a draft copy of v1.1.0');
    expect(box().value).toBe('1.2.1');

    createButton().click();
    tick(1000);
    expect(api.saveDraft).toHaveBeenCalledWith(jasmine.objectContaining({ id: 'piqi.patient', semver: '1.2.1' }), null, true);
    expect(result.created).toBe('1.2.1');
  }));

  it('says when the version typed is taken, and creates nothing', fakeAsync(() => {
    spyOn(api, 'saveDraft').and.callThrough();
    const result = open();
    type('1.1.0');
    expect(panel().textContent).toContain('v1.1.0 already exists (published)');

    createButton().click();
    tick(1000);
    expect(api.saveDraft).not.toHaveBeenCalled();
    expect(result.created).toBeUndefined();
  }));

  it('says when the version is missing or not three numbers', fakeAsync(() => {
    open();
    type('');
    expect(panel().textContent).toContain('Version is required');
    type('1.2');
    expect(panel().textContent).toContain('Use three numbers with dots, like 1.0.0');
  }));

  it('refuses leading zeros without asking the service, which would strip them', fakeAsync(() => {
    spyOn(api, 'checkIdAndSemver').and.callThrough();
    spyOn(api, 'saveDraft').and.callThrough();
    const result = open();
    type('01.03.0');
    expect(panel().textContent).toContain('Remove the leading zeros: 1.3.0');

    createButton().click();
    tick(1000);
    expect(api.checkIdAndSemver).not.toHaveBeenCalled();
    expect(api.saveDraft).not.toHaveBeenCalled();
    expect(result.created).toBeUndefined();
  }));

  it('asks the service once when leaving the box to click Create draft', fakeAsync(() => {
    spyOn(api, 'checkIdAndSemver').and.callThrough();
    open();
    box().value = '2.0.0';
    box().dispatchEvent(new Event('input'));
    box().dispatchEvent(new Event('blur'));
    createButton().click();
    tick(1000);
    expect(api.checkIdAndSemver).toHaveBeenCalledTimes(1);
  }));

  it('closes with nothing on Cancel', fakeAsync(() => {
    const result = open();
    (Array.from(panel().querySelectorAll('button')).find(b => b.textContent?.trim() === 'Cancel') as HTMLButtonElement).click();
    tick(500);
    expect(result.created).toBeNull();
  }));
});
