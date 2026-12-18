import { ComponentFixture, fakeAsync, TestBed, tick } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject, throwError } from 'rxjs';

import { RubricApiError } from '../../../services/gateway/validation/rubric.service';
import { FakeRubricEditorApi } from './data/fake-rubric-editor-api';
import { RUBRIC_EDITOR_API } from './data/rubric-editor-api';
import { RubricHistoryDialogComponent } from '../rubric-history-dialog/rubric-history-dialog.component';
import { RubricEditPageComponent } from './rubric-edit-page.component';

describe('RubricEditPageComponent', () => {
  let fixture: ComponentFixture<RubricEditPageComponent>;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';
  const saveButton = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'))
    .find(b => b.textContent?.trim() === 'Save draft') as HTMLButtonElement;
  const buttons = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button')).map(b => b.textContent?.trim());

  function open(rubricId: string, semver: string): void {
    params.next(convertToParamMap({ rubricId, semver }));
    tick(300);
    fixture.detectChanges();
  }

  beforeEach(() => {
    params = new BehaviorSubject(convertToParamMap({ rubricId: 'piqi.patient', semver: '1.2.0' }));
    TestBed.configureTestingModule({
      imports: [RubricEditPageComponent],
      providers: [
        provideRouter([]),
        provideNoopAnimations(),
        { provide: ActivatedRoute, useValue: { paramMap: params } },
        // the in-memory API, so these tests need no backend
        { provide: RUBRIC_EDITOR_API, useExisting: FakeRubricEditorApi }
      ]
    });
  });

  /** Creates the page inside the test's fake clock, so the fake's delayed answers can be ticked through. */
  function create(): void {
    fixture = TestBed.createComponent(RubricEditPageComponent);
    fixture.detectChanges();
  }

  it('shows loading, then a draft with Save draft and Publish version', fakeAsync(() => {
    create();
    expect(text()).toContain('Loading the rubric');

    tick(300);
    fixture.detectChanges();
    expect(((fixture.nativeElement as HTMLElement).querySelector('h1 input') as HTMLInputElement).value).toBe('Patient demographics');
    expect(text()).toContain('Draft');
    expect(buttons()).toContain('Save draft');
    expect(buttons()).toContain('Publish version');
    expect(buttons()).not.toContain('+ New version');
  }));

  it('shows a published version locked, with + New version and no Save', fakeAsync(() => {
    create();
    open('piqi.patient', '1.1.0');
    expect(text()).toContain('Published');
    expect(buttons()).toContain('+ New version');
    expect(buttons()).not.toContain('Save draft');
  }));

  it('says whether a retired version was ever published', fakeAsync(() => {
    create();
    open('piqi.patient', '1.0.0');
    expect(text()).toContain('Retired · was published');
  }));

  it('lists every check, and an off check says Off', fakeAsync(() => {
    create();
    open('piqi.patient', '1.2.0');
    const rows = (fixture.nativeElement as HTMLElement).querySelectorAll('rb-checks-card .ck');
    expect(rows.length).toBe(5);
    expect(rows[4].textContent).toContain('Off');
  }));

  it('shows the rubric id in the heading when there is no title', fakeAsync(() => {
    create();
    open('piqi.labs', '0.1.0');
    const heading = (fixture.nativeElement as HTMLElement).querySelector('h1 input') as HTMLInputElement;
    expect(heading.value).toBe('');
    expect(heading.placeholder).toBe('piqi.labs');
  }));

  it('keeps the heading and the Title field in step', fakeAsync(() => {
    create();
    open('piqi.patient', '1.2.0');
    const el = fixture.nativeElement as HTMLElement;
    const heading = el.querySelector('h1 input') as HTMLInputElement;
    const title = el.querySelector('#ov-title') as HTMLInputElement;

    heading.value = 'Renamed in the heading';
    heading.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(title.value).toBe('Renamed in the heading');

    title.value = 'Renamed in the card';
    title.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(heading.value).toBe('Renamed in the card');
  }));

  it('shows a locked version\'s title as plain text', fakeAsync(() => {
    create();
    open('piqi.patient', '1.1.0');
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1 input')).toBeNull();
    expect(el.querySelector('h1')?.textContent?.trim()).toBe('Patient demographics');
  }));

  it('says when the version does not exist, without a Try again button', fakeAsync(() => {
    create();
    open('piqi.patient', '9.9.9');
    expect(text()).toContain('This version does not exist');
    expect(buttons()).not.toContain('Try again');
  }));

  it('keeps Save draft disabled until something is edited', fakeAsync(() => {
    create();
    open('piqi.patient', '1.2.0');
    expect(saveButton().disabled).toBeTrue();
    const owner = (fixture.nativeElement as HTMLElement).querySelector('#ov-owner') as HTMLInputElement;
    owner.value = 'Someone';
    owner.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(saveButton().disabled).toBeFalse();
  }));

  it('View history opens the list page\'s history popup on this version', fakeAsync(() => {
    create();
    open('piqi.patient', '1.2.0');
    const dialog = TestBed.inject(MatDialog);
    spyOn(dialog, 'open').and.returnValue({} as never);
    fixture.componentInstance.onAction('history');
    expect(dialog.open).toHaveBeenCalledWith(RubricHistoryDialogComponent, jasmine.objectContaining({
      data: jasmine.objectContaining({ semver: '1.2.0', rubric: jasmine.objectContaining({ rubricId: 'piqi.patient' }) })
    }));
  }));

  describe('the issues card', () => {
    let api: FakeRubricEditorApi;
    const page = () => fixture.nativeElement as HTMLElement;

    beforeEach(fakeAsync(() => {
      create();
      open('piqi.patient', '1.2.0');
      api = TestBed.inject(FakeRubricEditorApi);
    }));

    it('lists what the service refused a save for, and Go to opens the check it is about', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.returnValue(throwError(() =>
        new RubricApiError('Invalid rubric', 400, ['checks[gender-valueset].parameters.valueSet: value set is not known'])));
      const owner = page().querySelector('#ov-owner') as HTMLInputElement;
      owner.value = 'Someone';
      owner.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      saveButton().click();
      tick();
      fixture.detectChanges();
      const card = page().querySelector('rb-issues-card')!;
      expect(card.textContent).toContain('1 issue to fix');
      expect(card.textContent).toContain('Check #3 · gender-valueset');
      expect(page().querySelector('[data-check-index="2"] rb-check-editor')).toBeNull();

      (card.querySelector('.item button') as HTMLButtonElement).click();
      fixture.detectChanges();
      tick();
      const form = page().querySelector('[data-check-index="2"] rb-check-editor');
      expect(form?.textContent?.split('value set is not known').length).withContext('shown once, under its field').toBe(2);
    }));

    it('shows the service\'s finding in a check form that was already open', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.returnValue(throwError(() =>
        new RubricApiError('Invalid rubric', 400, ['checks[gender-valueset].parameters.valueSet: value set is not known'])));
      (page().querySelector('[data-check-index="2"] .tog') as HTMLButtonElement).click();
      fixture.detectChanges();
      const owner = page().querySelector('#ov-owner') as HTMLInputElement;
      owner.value = 'Someone';
      owner.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      saveButton().click();
      tick();
      fixture.detectChanges();
      expect(page().querySelector('[data-check-index="2"] rb-check-editor')?.textContent).toContain('value set is not known');
    }));

    it('opens when Save draft is stopped by problems, and Hide closes it', fakeAsync(() => {
      const store = (fixture.componentInstance as unknown as { store: { draft(): object; setDraft(d: object): void } }).store;
      store.setDraft({ ...store.draft(), dimensions: [] });
      fixture.detectChanges();
      saveButton().click();
      tick();
      fixture.detectChanges();
      const card = page().querySelector('rb-issues-card')!;
      expect(card.textContent).toContain('Dimensions');

      (card.querySelector('.card-eyebrow button') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(page().querySelector('rb-issues-card')).toBeNull();
    }));
  });

  describe('Save draft', () => {
    let snackBar: MatSnackBar;
    let api: FakeRubricEditorApi;

    function editTitle(value: string): void {
      const title = (fixture.nativeElement as HTMLElement).querySelector('#ov-title') as HTMLInputElement;
      title.value = value;
      title.dispatchEvent(new Event('input'));
      fixture.detectChanges();
    }
    const toasted = (message: string) => expect(snackBar.open).toHaveBeenCalledWith(message, undefined, jasmine.any(Object));
    const dialogButton = (label: string) => Array.from(document.querySelectorAll('rb-save-conflict-dialog button'))
      .find(b => b.textContent?.trim() === label) as HTMLButtonElement;

    beforeEach(fakeAsync(() => {
      create();
      open('piqi.patient', '1.2.0');
      snackBar = TestBed.inject(MatSnackBar);
      api = TestBed.inject(FakeRubricEditorApi);
      spyOn(snackBar, 'open').and.callThrough();
    }));

    it('saves the edits, is busy meanwhile, and has nothing left to save after', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.callThrough();
      editTitle('Patient basics');
      saveButton().click();
      fixture.detectChanges();
      expect(saveButton().disabled).withContext('busy').toBeTrue();
      expect(api.saveDraft).toHaveBeenCalledWith(jasmine.objectContaining({ title: 'Patient basics' }), jasmine.stringContaining('mock-'), false);

      tick(300);
      fixture.detectChanges();
      toasted('Draft v1.2.0 saved');
      expect(saveButton().disabled).withContext('nothing to save').toBeTrue();
    }));

    it('points at the problems instead of sending a draft the service would refuse', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.callThrough();
      const store = (fixture.componentInstance as unknown as { store: { draft(): object; setDraft(d: object): void } }).store;
      store.setDraft({ ...store.draft(), dimensions: [] });
      fixture.detectChanges();
      saveButton().click();
      tick();
      expect(api.saveDraft).not.toHaveBeenCalled();
      expect((snackBar.open as jasmine.Spy).calls.mostRecent().args[0]).toMatch(/^Fix .* before saving$/);
    }));

    it('asks what to do when someone else saved first, and Save mine anyway replaces theirs', fakeAsync(() => {
      api.changeBehindTheScenes('piqi.patient', '1.2.0');
      editTitle('Patient basics');
      saveButton().click();
      tick(300);
      fixture.detectChanges();
      expect(document.querySelector('rb-save-conflict-dialog')?.textContent).toContain('This draft was changed by someone else');
      expect(document.querySelector('rb-save-conflict-dialog')?.textContent).toContain('Patient basics v1.2.0');

      spyOn(api, 'saveDraft').and.callThrough();
      dialogButton('Save mine anyway').click();
      tick(300);
      fixture.detectChanges();
      expect(api.saveDraft).toHaveBeenCalledWith(jasmine.anything(), null, false);
      toasted('Draft v1.2.0 saved');
      expect(saveButton().disabled).toBeTrue();
      tick(500);
    }));

    it('Reload their version drops the edits', fakeAsync(() => {
      api.changeBehindTheScenes('piqi.patient', '1.2.0');
      editTitle('Patient basics');
      saveButton().click();
      tick(300);
      fixture.detectChanges();

      dialogButton('Reload their version').click();
      tick(300);
      fixture.detectChanges();
      toasted('Reloaded the latest saved version. Your changes were discarded.');
      expect(((fixture.nativeElement as HTMLElement).querySelector('#ov-title') as HTMLInputElement).value).toBe('Patient demographics');
      expect(saveButton().disabled).toBeTrue();
      tick(500);
    }));
  });
  describe('leaving the page', () => {
    let api: FakeRubricEditorApi;
    const page = () => fixture.nativeElement as HTMLElement;
    const leaveDialog = () => document.querySelector('rb-leave-dialog') as HTMLElement | null;
    const clickIn = (selector: string, label: string) => (Array.from(document.querySelectorAll(`${selector} button`))
      .find(b => b.textContent?.trim() === label) as HTMLButtonElement).click();

    function editTitle(value: string): void {
      const title = page().querySelector('#ov-title') as HTMLInputElement;
      title.value = value;
      title.dispatchEvent(new Event('input'));
      fixture.detectChanges();
    }
    /** Starts canLeave() and records its answer once it settles. */
    function tryToLeave(): { answer?: boolean } {
      const result: { answer?: boolean } = {};
      void Promise.resolve(fixture.componentInstance.canLeave()).then(answer => result.answer = answer);
      tick();
      fixture.detectChanges();
      return result;
    }

    beforeEach(fakeAsync(() => {
      create();
      open('piqi.patient', '1.2.0');
      api = TestBed.inject(FakeRubricEditorApi);
    }));
    afterEach(() => TestBed.inject(MatDialog).closeAll());

    it('lets you go without asking when nothing changed', fakeAsync(() => {
      expect(tryToLeave().answer).toBeTrue();
      expect(leaveDialog()).toBeNull();
    }));

    it('asks first, and Discard changes leaves without saving', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.callThrough();
      editTitle('Patient basics');
      const result = tryToLeave();
      expect(leaveDialog()?.textContent).toContain('You have unsaved changes');
      expect(result.answer).toBeUndefined();

      clickIn('rb-leave-dialog', 'Discard changes');
      tick(500);
      expect(result.answer).toBeTrue();
      expect(api.saveDraft).not.toHaveBeenCalled();
    }));

    it('stays when the dialog is closed', fakeAsync(() => {
      editTitle('Patient basics');
      const result = tryToLeave();
      TestBed.inject(MatDialog).closeAll();
      tick(500);
      expect(result.answer).toBeFalse();
    }));

    it('Save changes saves the draft, then leaves', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.callThrough();
      editTitle('Patient basics');
      const result = tryToLeave();
      clickIn('rb-leave-dialog', 'Save changes');
      tick(300);
      expect(api.saveDraft).toHaveBeenCalledWith(jasmine.objectContaining({ title: 'Patient basics' }), jasmine.any(String), false);
      expect(result.answer).toBeTrue();
      tick(500);
    }));

    it('stays when the save hits a conflict and it is cancelled', fakeAsync(() => {
      api.changeBehindTheScenes('piqi.patient', '1.2.0');
      editTitle('Patient basics');
      const result = tryToLeave();
      clickIn('rb-leave-dialog', 'Save changes');
      tick(300);
      fixture.detectChanges();
      expect(document.querySelector('rb-save-conflict-dialog')).not.toBeNull();

      clickIn('rb-save-conflict-dialog', 'Cancel');
      tick(500);
      expect(result.answer).toBeFalse();
    }));

    it('offers Keep editing when only an open check form has edits', fakeAsync(() => {
      (page().querySelector('rb-checks-card .ck .tog') as HTMLButtonElement).click();
      fixture.detectChanges();
      const id = page().querySelector('#ck0-id') as HTMLInputElement;
      id.value = 'renamed';
      id.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(saveButton().disabled).withContext('the draft itself has not changed').toBeTrue();

      const result = tryToLeave();
      expect(leaveDialog()?.textContent).toContain('A check you\'re editing has changes');
      clickIn('rb-leave-dialog', 'Keep editing');
      tick(500);
      expect(result.answer).toBeFalse();
    }));

    it('has the browser warn before closing the tab only while there is unsaved work', fakeAsync(() => {
      // called directly: a real beforeunload on window would make Karma report a page reload
      const unload = () => ({ preventDefault: jasmine.createSpy('preventDefault'), returnValue: undefined as unknown }) as unknown as BeforeUnloadEvent;
      const clean = unload();
      fixture.componentInstance.onBeforeUnload(clean);
      expect(clean.preventDefault).not.toHaveBeenCalled();

      editTitle('Patient basics');
      const dirty = unload();
      fixture.componentInstance.onBeforeUnload(dirty);
      expect(dirty.preventDefault).toHaveBeenCalled();
    }));
  });
});
