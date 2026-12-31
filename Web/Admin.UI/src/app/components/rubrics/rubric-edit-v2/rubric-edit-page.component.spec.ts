import { ComponentFixture, fakeAsync, TestBed, tick } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { BehaviorSubject, throwError } from 'rxjs';

import { IRubricDefinition } from '../../../interfaces/validation/rubric.interface';
import { newDefinition } from '../rubric-draft';
import { EDITOR_DEFINITION_STATE, EDITOR_ERRORS_STATE } from '../rubric-editor/rubric-editor-state';
import { RubricApiError, SERVICE_UNREACHABLE } from '../../../services/gateway/validation/rubric.service';
import { FakeRubricEditorApi } from './data/fake-rubric-editor-api';
import { RUBRIC_EDITOR_API } from './data/rubric-editor-api';
import { RubricHistoryDialogComponent } from '../rubric-history-dialog/rubric-history-dialog.component';
import { RubricEditPageComponent } from './rubric-edit-page.component';
import { RUBRIC_V2_TEXT } from '../rubric-v2-shared/rubric-v2-text.constants';
import { SETTINGS_RETRY_MS } from '../rubric-v2-shared/settings-labels';
import { tooltipOf } from '../../core/tooltip/tooltip.testing';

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
    expect((fixture.nativeElement as HTMLElement).querySelector('h1')?.textContent?.trim()).toBe('piqi.patient');
    expect(text()).toContain('Draft');
    expect(buttons()).toContain('Save draft');
    expect(buttons()).toContain('Publish version');
    expect(buttons()).not.toContain('+ New version');
  }));

  it('shows a draft read-only with Try again while the settings cannot be read, and editable after', fakeAsync(() => {
    const api = TestBed.inject(FakeRubricEditorApi);
    const real = api.getSettings.bind(api);
    const settings = spyOn(api, 'getSettings').and.returnValue(throwError(() => new RubricApiError('down', 503)));
    create();
    tick(300 + SETTINGS_RETRY_MS);
    fixture.detectChanges();
    const alert = () => (fixture.nativeElement as HTMLElement).querySelector('.settings-alert');
    const description = () => (fixture.nativeElement as HTMLElement).querySelector('#ov-description') as HTMLTextAreaElement;
    const words = RUBRIC_V2_TEXT.settingsAlert;
    expect(alert()?.textContent).toContain(words.heading);
    expect(alert()?.textContent).toContain(words.version);
    expect(alert()?.querySelector('p')?.textContent).withContext('only the details name the settings').not.toContain('settings');
    expect(alert()?.querySelector('details')?.textContent).toContain(words.reason('down'));
    expect(alert()?.textContent).not.toContain(words.keepsFailing);
    expect(description().disabled).toBeTrue();
    const publish = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'))
      .find(b => b.textContent?.trim() === 'Publish version') as HTMLButtonElement;
    expect(publish.disabled).toBeTrue();

    (alert()!.querySelector('button') as HTMLButtonElement).click();
    tick(0);
    fixture.detectChanges();
    expect(alert()?.textContent).withContext('Try again failed too').toContain(words.keepsFailing);

    settings.and.callFake(real);
    (alert()!.querySelector('button') as HTMLButtonElement).click();
    tick(300);
    fixture.detectChanges();
    expect(alert()).toBeNull();
    expect(description().disabled).toBeFalse();
  }));

  it('shows a published version locked, with + New version and no Save', fakeAsync(() => {
    create();
    open('piqi.patient', '1.1.0');
    expect(text()).toContain('Published');
    expect(buttons()).toContain('+ New version');
    expect(buttons()).not.toContain('Save draft');
  }));

  it('says only Retired for a retired version, not what it was retired from', fakeAsync(() => {
    create();
    open('piqi.patient', '1.0.0');
    expect(text()).toContain('Retired');
    expect(text()).not.toContain('was published');
  }));

  it('lists every check, and an off check says Off', fakeAsync(() => {
    create();
    open('piqi.patient', '1.2.0');
    const rows = (fixture.nativeElement as HTMLElement).querySelectorAll('rb-checks-card .ck');
    expect(rows.length).toBe(5);
    expect(rows[4].textContent).toContain('Off');
  }));

  it('shows the rubric id in the heading, not editable, with or without a description', fakeAsync(() => {
    create();
    open('piqi.labs', '0.1.0');
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1 input')).toBeNull();
    expect(el.querySelector('h1')?.textContent?.trim()).toBe('piqi.labs');
  }));

  it('edits the description in the Overview card, in a multi-line box, leaving the heading alone', fakeAsync(() => {
    create();
    open('piqi.patient', '1.2.0');
    const el = fixture.nativeElement as HTMLElement;
    const description = el.querySelector('#ov-description') as HTMLTextAreaElement;
    expect(description.tagName).toBe('TEXTAREA');
    description.value = 'Line one\nLine two';
    description.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(el.querySelector('h1')?.textContent?.trim()).toBe('piqi.patient');
    expect(description.value).toBe('Line one\nLine two');
  }));

  it('shows a locked version\'s rubric id as the heading', fakeAsync(() => {
    create();
    open('piqi.patient', '1.1.0');
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1 input')).toBeNull();
    expect(el.querySelector('h1')?.textContent?.trim()).toBe('piqi.patient');
    expect((el.querySelector('#ov-description') as HTMLTextAreaElement).disabled).toBeTrue();
  }));

  it('shows only the service-down message, with Try again and Back to the list, when the service cannot be reached', fakeAsync(() => {
    const api = TestBed.inject(FakeRubricEditorApi);
    const real = api.getVersion.bind(api);
    const getVersion = spyOn(api, 'getVersion').and.returnValue(throwError(() => new RubricApiError(SERVICE_UNREACHABLE, 502)));
    create();
    tick(300);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const down = () => el.querySelector('rb-service-down');
    expect(down()?.textContent).toContain(RUBRIC_V2_TEXT.serviceDown.heading);
    expect(down()?.querySelector('[role="heading"]')?.getAttribute('aria-level')).withContext('the only heading on the page').toBe('1');
    expect(down()?.querySelector('a')?.textContent?.trim()).toBe(RUBRIC_V2_TEXT.page.backToList);
    expect(el.querySelector('.message')).withContext('not the general load failure as well').toBeNull();

    getVersion.and.callFake(real);
    (down()!.querySelector('button') as HTMLButtonElement).click();
    tick(300);
    fixture.detectChanges();
    expect(down()).toBeNull();
    expect(el.querySelector('h1')?.textContent?.trim()).toBe('piqi.patient');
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

    it('lists a numeric scoring problem too, so the card and the side rail give the same count', fakeAsync(() => {
      const store = (fixture.componentInstance as unknown as { store: { draft(): IRubricDefinition; setDraft(d: IRubricDefinition): void } }).store;
      store.setDraft({
        ...store.draft(),
        scoringPolicy: { type: 'piqi-check-score', thresholds: { acceptable: 60, acceptableWithWarnings: 70 }, warningCredit: 0.5 }
      });
      fixture.detectChanges();
      saveButton().click();
      tick();
      fixture.detectChanges();
      const card = page().querySelector('rb-issues-card');
      expect(card?.textContent).withContext('the card opens even when the only problem is numeric').toContain('1 issue to fix');
      expect(card?.textContent).toContain('ScoringWith warnings must be lower than Acceptable');
      expect(page().querySelector('rb-side-rail')?.textContent).toContain('1 validation issue to fix');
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

  it('opens the issues card when an import hands over the service\'s errors', fakeAsync(() => {
    window.history.replaceState({ [EDITOR_DEFINITION_STATE]: { ...newDefinition(), id: 'imported' }, [EDITOR_ERRORS_STATE]: ['Something is wrong'] }, '');
    params.next(convertToParamMap({}));
    create();
    tick(300);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('rb-issues-card')?.textContent).toContain('Something is wrong');
  }));

  describe('Save draft', () => {
    let snackBar: MatSnackBar;
    let api: FakeRubricEditorApi;

    function editDescription(value: string): void {
      const description = (fixture.nativeElement as HTMLElement).querySelector("#ov-description") as HTMLTextAreaElement;
      description.value = value;
      description.dispatchEvent(new Event('input'));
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
      editDescription('Patient basics');
      saveButton().click();
      fixture.detectChanges();
      expect(saveButton().disabled).withContext('busy').toBeTrue();
      expect(api.saveDraft).toHaveBeenCalledWith(jasmine.objectContaining({ description: 'Patient basics' }), jasmine.stringContaining('mock-'), false);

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
      editDescription('Patient basics');
      saveButton().click();
      tick(300);
      fixture.detectChanges();
      expect(document.querySelector('rb-save-conflict-dialog')?.textContent).toContain('This draft was changed by someone else');
      expect(document.querySelector('rb-save-conflict-dialog')?.textContent).toContain('piqi.patient v1.2.0');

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
      editDescription('Patient basics');
      saveButton().click();
      tick(300);
      fixture.detectChanges();

      dialogButton('Reload their version').click();
      tick(300);
      fixture.detectChanges();
      toasted('Reloaded the latest saved version. Your changes were discarded.');
      expect(((fixture.nativeElement as HTMLElement).querySelector("#ov-description") as HTMLTextAreaElement).value).toBe('Patient demographics');
      expect(saveButton().disabled).toBeTrue();
      tick(500);
    }));

  });

  describe('the header while scrolling', () => {
    it('stays at the top and says when there are unsaved changes', fakeAsync(() => {
      create();
      open('piqi.patient', '1.2.0');
      const el = fixture.nativeElement as HTMLElement;
      const header = el.querySelector('rb-editor-header') as HTMLElement;
      expect(getComputedStyle(header).position).toBe('sticky');
      expect(el.querySelector('.unsaved')).toBeNull();
      const description = el.querySelector('#ov-description') as HTMLTextAreaElement;
      description.value = 'Patient basics';
      description.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      expect(el.querySelector('.unsaved')?.textContent?.trim()).toBe('Unsaved changes');
    }));

    it('keeps scroll targets and the side rail clear of the header, and lets go on leaving', fakeAsync(() => {
      create();
      open('piqi.patient', '1.2.0');
      tick(50);
      fixture.detectChanges();
      const height = (fixture.nativeElement as HTMLElement).querySelector('rb-editor-header')!.getBoundingClientRect().height;
      expect(document.documentElement.style.scrollPaddingTop).toBe(`${Math.round(height) + 16}px`);
      expect((fixture.nativeElement as HTMLElement).style.getPropertyValue('--rv2-head-h')).toBe(`${Math.round(height)}px`);
      fixture.destroy();
      expect(document.documentElement.style.scrollPaddingTop).toBe('');
    }));
  });

  describe('leaving the page', () => {
    let api: FakeRubricEditorApi;
    const page = () => fixture.nativeElement as HTMLElement;
    const leaveDialog = () => document.querySelector('rb-leave-dialog') as HTMLElement | null;
    const clickIn = (selector: string, label: string) => (Array.from(document.querySelectorAll(`${selector} button`))
      .find(b => b.textContent?.trim() === label) as HTMLButtonElement).click();

    function editDescription(value: string): void {
      const description = page().querySelector("#ov-description") as HTMLTextAreaElement;
      description.value = value;
      description.dispatchEvent(new Event('input'));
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
      editDescription('Patient basics');
      const result = tryToLeave();
      expect(leaveDialog()?.textContent).toContain('You have unsaved changes');
      expect(result.answer).toBeUndefined();

      clickIn('rb-leave-dialog', 'Discard changes');
      tick(500);
      expect(result.answer).toBeTrue();
      expect(api.saveDraft).not.toHaveBeenCalled();
    }));

    it('stays when the dialog is closed', fakeAsync(() => {
      editDescription('Patient basics');
      const result = tryToLeave();
      TestBed.inject(MatDialog).closeAll();
      tick(500);
      expect(result.answer).toBeFalse();
    }));

    it('Save changes saves the draft, then leaves', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.callThrough();
      editDescription('Patient basics');
      const result = tryToLeave();
      clickIn('rb-leave-dialog', 'Save changes');
      tick(300);
      expect(api.saveDraft).toHaveBeenCalledWith(jasmine.objectContaining({ description: 'Patient basics' }), jasmine.any(String), false);
      expect(result.answer).toBeTrue();
      tick(500);
    }));

    it('stays when the save hits a conflict and it is cancelled', fakeAsync(() => {
      api.changeBehindTheScenes('piqi.patient', '1.2.0');
      editDescription('Patient basics');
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

      editDescription('Patient basics');
      const dirty = unload();
      fixture.componentInstance.onBeforeUnload(dirty);
      expect(dirty.preventDefault).toHaveBeenCalled();
    }));
  });
  describe('a new rubric', () => {
    let api: FakeRubricEditorApi;
    let navigate: jasmine.Spy;
    const page = () => fixture.nativeElement as HTMLElement;
    const inDialog = (selector: string) => document.querySelector(selector) as HTMLElement | null;
    const clickIn = (selector: string, label: string) => (Array.from(document.querySelectorAll(`${selector} button`))
      .find(b => b.textContent?.trim() === label) as HTMLButtonElement).click();

    function typeAndLeave(selector: string, value: string): void {
      const box = page().querySelector(selector) as HTMLInputElement;
      box.value = value;
      box.dispatchEvent(new Event('input'));
      box.dispatchEvent(new Event('blur'));
      fixture.detectChanges();
      tick(300);
      fixture.detectChanges();
    }

    beforeEach(fakeAsync(() => {
      params.next(convertToParamMap({})); // /rubrics-v2/-/new: a blank rubric, version 1.0.0
      create();
      tick(300);
      fixture.detectChanges();
      api = TestBed.inject(FakeRubricEditorApi);
      navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    }));
    afterEach(() => TestBed.inject(MatDialog).closeAll());

    it('asks nothing when the id is free', fakeAsync(() => {
      spyOn(api, 'checkIdAndSemver').and.callThrough();
      typeAndLeave('#ov-id', 'brand.new');
      expect(api.checkIdAndSemver).toHaveBeenCalledWith('brand.new', '1.0.0');
      expect(inDialog('rb-rubric-exists-dialog')).toBeNull();

      typeAndLeave('#ov-version', '1.0.0');
      expect(api.checkIdAndSemver).withContext('the same pair is not checked twice').toHaveBeenCalledTimes(1);
    }));

    it('says when the id is already a rubric\'s, and Continue with a new rubric clears the id and starts the version at 1.0.0', fakeAsync(() => {
      typeAndLeave('#ov-version', '2.0.0');
      typeAndLeave('#ov-id', 'piqi.patient');
      expect(inDialog('rb-rubric-exists-dialog')?.textContent).toContain('A rubric with the id piqi.patient is already registered');

      clickIn('rb-rubric-exists-dialog', 'Continue with a new rubric');
      tick(500);
      fixture.detectChanges();
      expect((page().querySelector('#ov-id') as HTMLInputElement).value).toBe('');
      expect((page().querySelector('#ov-version') as HTMLInputElement).value).toBe('1.0.0');
      expect(document.activeElement?.id).withContext('the user types another id next').toBe('ov-id');
    }));

    it('closing the popup without choosing (Esc, clicking outside) also clears the taken id and starts at 1.0.0', fakeAsync(() => {
      typeAndLeave('#ov-version', '2.0.0');
      typeAndLeave('#ov-id', 'piqi.patient');
      TestBed.inject(MatDialog).closeAll();
      tick(500);
      fixture.detectChanges();
      expect((page().querySelector('#ov-id') as HTMLInputElement).value).toBe('');
      expect((page().querySelector('#ov-version') as HTMLInputElement).value).toBe('1.0.0');
    }));

    it('Cancel on the New version popup goes back to a new rubric: the taken id is cleared', fakeAsync(() => {
      spyOn(api, 'checkIdAndSemver').and.callThrough();
      typeAndLeave('#ov-id', 'piqi.patient');
      clickIn('rb-rubric-exists-dialog', 'Create new version');
      tick(500);
      fixture.detectChanges();

      clickIn('rb-new-version-dialog', 'Cancel');
      tick(500);
      fixture.detectChanges();
      expect(inDialog('rb-new-version-dialog')).toBeNull();
      expect((page().querySelector('#ov-id') as HTMLInputElement).value).toBe('');
      expect((page().querySelector('#ov-version') as HTMLInputElement).value).toBe('1.0.0');
      expect(navigate).not.toHaveBeenCalled();

      typeAndLeave('#ov-id', 'piqi.patient');
      expect(inDialog('rb-rubric-exists-dialog')).withContext('typing the taken id again asks again').not.toBeNull();
    }));

    it('Create new version copies the rubric\'s newest version and opens the new draft, without asking to leave', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.callThrough();
      typeAndLeave('#ov-id', 'piqi.patient');
      clickIn('rb-rubric-exists-dialog', 'Create new version');
      tick(500);
      fixture.detectChanges();
      const popup = inDialog('rb-new-version-dialog')!;
      expect(popup.textContent).toContain('Starts as a draft copy of v1.2.0');
      expect((popup.querySelector('#nv-semver') as HTMLInputElement).value).toBe('1.2.1');

      clickIn('rb-new-version-dialog', 'Create draft');
      tick(1000);
      expect(api.saveDraft).toHaveBeenCalledWith(jasmine.objectContaining({ id: 'piqi.patient', semver: '1.2.1', description: 'Patient demographics' }), null, true);
      expect(navigate).toHaveBeenCalledWith(['/rubrics-v2', 'piqi.patient', 'versions', '1.2.1']);
      expect((fixture.componentInstance as unknown as { hasUnsavedWork(): boolean }).hasUnsavedWork()).withContext('the blank rubric was edited').toBeTrue();
      let answer: boolean | undefined;
      void Promise.resolve(fixture.componentInstance.canLeave()).then(value => answer = value);
      tick();
      expect(answer).withContext('the work here was given up knowingly').toBeTrue();
      expect(inDialog('rb-leave-dialog')).toBeNull();
    }));

    it('Save changes on the way out saves it and goes where the user clicked, not to the new rubric', fakeAsync(() => {
      spyOn(api, 'saveDraft').and.callThrough();
      typeAndLeave('#ov-id', 'brand.new');
      const store = (fixture.componentInstance as unknown as { store: { draft(): IRubricDefinition; setDraft(d: IRubricDefinition): void } }).store;
      store.setDraft({ ...store.draft(), checks: [{ id: 'ck-1', type: 'FHIRPATH', dimension: 'CONFORMANCE', severityOverride: 'ERROR', parameters: { expression: 'true' } }] });
      fixture.detectChanges();

      let answer: boolean | undefined;
      void Promise.resolve(fixture.componentInstance.canLeave()).then(value => answer = value);
      tick();
      fixture.detectChanges();
      clickIn('rb-leave-dialog', 'Save changes');
      tick(1000);
      expect(api.saveDraft).toHaveBeenCalledWith(jasmine.objectContaining({ id: 'brand.new' }), null, true);
      expect(answer).toBeTrue();
      expect(navigate).not.toHaveBeenCalled();
    }));
  });

  describe('+ New version', () => {
    it('offers a draft copy of the version shown, at the next free version', fakeAsync(() => {
      create();
      open('piqi.patient', '1.1.0');
      const button = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'))
        .find(b => b.textContent?.trim() === '+ New version') as HTMLButtonElement;
      button.click();
      tick();
      fixture.detectChanges();
      const popup = document.querySelector('rb-new-version-dialog')!;
      expect(popup.textContent).toContain('Starts as a draft copy of v1.1.0');
      expect((popup.querySelector('#nv-semver') as HTMLInputElement).value).toBe('1.2.1');
      TestBed.inject(MatDialog).closeAll();
      tick(500);
    }));
  });

  describe('numeric scoring', () => {
    it('is saved with its thresholds, warning credit and check weights', fakeAsync(() => {
      create();
      open('piqi.patient', '1.2.0');
      const api = TestBed.inject(FakeRubricEditorApi);
      spyOn(api, 'saveDraft').and.callThrough();
      const store = (fixture.componentInstance as unknown as { store: { draft(): IRubricDefinition; setDraft(d: IRubricDefinition): void } }).store;
      const draft = store.draft();
      store.setDraft({
        ...draft,
        scoringPolicy: { type: 'piqi-check-score', thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 },
        checks: draft.checks.map((check, index) => index === 0 ? { ...check, weight: 3 } : check)
      });
      fixture.detectChanges();
      saveButton().click();
      tick(300);
      const sent = (api.saveDraft as jasmine.Spy).calls.mostRecent().args[0] as IRubricDefinition;
      expect(sent.scoringPolicy).toEqual({ type: 'piqi-check-score', thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 });
      expect(sent.checks[0].weight).toBe(3);
      expect(sent.checks.slice(1).every(check => check.weight === 1)).withContext('untouched weights are sent as the 1 shown').toBeTrue();
      tick(500);
    }));

    describe('Test check sends the checks and policy as Save would send them', () => {
      type Page = { store: { draft(): IRubricDefinition; setDraft(d: IRubricDefinition): void } };
      let store: Page['store'];
      let open: jasmine.Spy;

      beforeEach(async () => {
        create(); // opens piqi.patient 1.2.0
        await new Promise(resolve => setTimeout(resolve, 400)); // the fake API answers after 250 ms
        store = (fixture.componentInstance as unknown as Page).store;
        open = spyOn(TestBed.inject(MatDialog), 'open').and.returnValue({} as never);
      });

      async function testFirstCheck(change: Partial<IRubricDefinition['checks'][number]>): Promise<IRubricDefinition> {
        await fixture.componentInstance.testChecks([{ ...store.draft().checks[0], ...change }]);
        return (open.calls.mostRecent().args[1]?.data as { definition: IRubricDefinition }).definition;
      }

      it('a non-numeric type: no thresholds, credit or weights, even those the draft keeps from numeric', async () => {
        store.setDraft({
          ...store.draft(),
          scoringPolicy: { type: 'piqi-dimension-status', rollup: 'worst-of', thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 }
        });
        const tested = await testFirstCheck({ weight: 4 });
        expect(tested.scoringPolicy).toEqual({ type: 'piqi-dimension-status', rollup: 'worst-of' });
        expect(tested.checks.length).toBe(1);
        expect('weight' in tested.checks[0]).toBeFalse();
      });

      it('numeric: an untouched weight is the 1 shown, and text is trimmed as a save trims it', async () => {
        store.setDraft({
          ...store.draft(),
          scoringPolicy: { type: 'piqi-check-score', thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 }
        });
        const tested = await testFirstCheck({ id: '  us-core-patient  ', weight: undefined });
        expect(tested.scoringPolicy).toEqual({ type: 'piqi-check-score', thresholds: { acceptable: 85, acceptableWithWarnings: 60 }, warningCredit: 0.4 });
        expect(tested.checks[0].weight).toBe(1);
        expect(tested.checks[0].id).toBe('us-core-patient');
      });

      it('is off while the scoring settings have a problem: the buttons say why, and nothing opens', async () => {
        store.setDraft({
          ...store.draft(),
          scoringPolicy: { type: 'piqi-check-score', thresholds: { acceptable: 60, acceptableWithWarnings: 70 }, warningCredit: 0.5 }
        });
        fixture.detectChanges();
        const testChecks = (fixture.nativeElement as HTMLElement).querySelector('rb-checks-card .btn-test') as HTMLButtonElement;
        expect(testChecks.disabled).toBeTrue();
        expect(tooltipOf(testChecks)).toBe('Fix the scoring settings first');
        await fixture.componentInstance.testChecks([store.draft().checks[0]]);
        expect(open).not.toHaveBeenCalled();
      });

      it('saves nothing', async () => {
        const api = TestBed.inject(FakeRubricEditorApi);
        spyOn(api, 'saveDraft').and.callThrough();
        await testFirstCheck({});
        expect(api.saveDraft).not.toHaveBeenCalled();
      });
    });
  });
  describe('Publish version', () => {
    let api: FakeRubricEditorApi;
    let snackBar: MatSnackBar;
    const publishButton = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'))
      .find(b => b.textContent?.trim() === 'Publish version') as HTMLButtonElement;
    const popup = () => document.querySelector('rb-lifecycle-dialog') as HTMLElement | null;
    const toasted = (message: string) => expect(snackBar.open).toHaveBeenCalledWith(message, undefined, jasmine.any(Object));
    function clickPublish(): void {
      publishButton().click();
      tick();
      fixture.detectChanges();
    }

    beforeEach(fakeAsync(() => {
      create();
      api = TestBed.inject(FakeRubricEditorApi);
      snackBar = TestBed.inject(MatSnackBar);
      spyOn(snackBar, 'open').and.callThrough();
      api.completeDryRun('piqi.patient', '1.2.0');
      open('piqi.patient', '1.2.0');
    }));
    afterEach(() => TestBed.inject(MatDialog).closeAll());

    it('is offered only once the draft has had a dry run', fakeAsync(() => {
      expect(publishButton().disabled).toBeFalse();
      open('piqi.labs', '0.1.0');
      expect(publishButton().disabled).toBeTrue();
    }));

    it('asks first, then publishes and goes to the list without asking to leave', fakeAsync(() => {
      const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
      clickPublish();
      expect(popup()?.textContent).toContain('Publish v1.2.0?');

      (popup()!.querySelector('.confirm') as HTMLButtonElement).click();
      tick(1000);
      fixture.detectChanges();
      toasted('v1.2.0 published');
      expect(navigate).toHaveBeenCalledWith(['/rubrics-v2']);
      expect(fixture.componentInstance['store'].status()).toBe('PUBLISHED');
      let answer: boolean | undefined;
      void Promise.resolve(fixture.componentInstance.canLeave()).then(a => answer = a);
      tick();
      expect(answer).toBeTrue();
    }));

    it('publishes nothing when cancelled', fakeAsync(() => {
      spyOn(api, 'publish').and.callThrough();
      clickPublish();
      (popup()!.querySelector('.cancel') as HTMLButtonElement).click();
      tick(500);
      expect(api.publish).not.toHaveBeenCalled();
    }));

    it('says why when the service refuses, and stays on the version', fakeAsync(() => {
      const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
      spyOn(api, 'publish').and.returnValue(throwError(() => new RubricApiError('The draft was saved again while it was being published.', 409)));
      clickPublish();
      (popup()!.querySelector('.confirm') as HTMLButtonElement).click();
      tick(1000);
      toasted('The service did not publish this version: The draft was saved again while it was being published.');
      expect(navigate).not.toHaveBeenCalled();
    }));

    it('asks to finish the checks being edited first, without opening the popup', fakeAsync(() => {
      const page = fixture.nativeElement as HTMLElement;
      (page.querySelector('rb-checks-card .ck .tog') as HTMLButtonElement).click();
      fixture.detectChanges();
      const id = page.querySelector('#ck0-id') as HTMLInputElement;
      id.value = 'renamed';
      id.dispatchEvent(new Event('input'));
      fixture.detectChanges();

      clickPublish();
      expect(popup()).toBeNull();
      toasted('Save or cancel the checks you\'re editing before publishing.');
    }));
  });
  describe('Retire and Delete', () => {
    let api: FakeRubricEditorApi;
    let snackBar: MatSnackBar;
    let navigate: jasmine.Spy;
    const popup = () => document.querySelector('rb-lifecycle-dialog') as HTMLElement | null;
    const toasted = (message: string) => expect(snackBar.open).toHaveBeenCalledWith(message, undefined, jasmine.any(Object));
    function choose(action: 'retire' | 'delete'): void {
      fixture.componentInstance.onAction(action);
      tick();
      fixture.detectChanges();
    }
    function confirm(): void {
      (popup()!.querySelector('.confirm') as HTMLButtonElement).click();
      tick(1000);
      fixture.detectChanges();
    }

    beforeEach(fakeAsync(() => {
      create();
      api = TestBed.inject(FakeRubricEditorApi);
      snackBar = TestBed.inject(MatSnackBar);
      spyOn(snackBar, 'open').and.callThrough();
      navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    }));
    afterEach(() => TestBed.inject(MatDialog).closeAll());

    it('Retire asks first, then goes to the list', fakeAsync(() => {
      open('piqi.patient', '1.1.0');
      choose('retire');
      expect(popup()?.textContent).toContain('Retire v1.1.0?');
      expect(popup()?.textContent).toContain('It stops being used for new validation runs and is kept for the record. This can\'t be undone.');

      confirm();
      toasted('v1.1.0 retired');
      expect(fixture.componentInstance['store'].status()).toBe('RETIRED');
      expect(navigate).toHaveBeenCalledWith(['/rubrics-v2']);
    }));

    it('offers a draft Delete but not Retire, and a published version Retire but not Delete', fakeAsync(() => {
      const actionsOf = () => fixture.componentInstance['store'].menuSections().flat().map((item: { action: string }) => item.action);
      open('piqi.patient', '1.2.0');
      expect(actionsOf()).toContain('delete');
      expect(actionsOf()).not.toContain('retire');
      spyOn(api, 'retire').and.callThrough();
      choose('retire');
      expect(popup()).toBeNull();
      expect(api.retire).not.toHaveBeenCalled();

      open('piqi.patient', '1.1.0');
      expect(actionsOf()).toContain('retire');
      expect(actionsOf()).not.toContain('delete');
    }));

    it('Cancel retires and deletes nothing', fakeAsync(() => {
      spyOn(api, 'retire').and.callThrough();
      spyOn(api, 'deleteDraft').and.callThrough();
      for (const [semver, action] of [['1.1.0', 'retire'], ['1.2.0', 'delete']] as const) {
        open('piqi.patient', semver);
        choose(action);
        (popup()!.querySelector('.cancel') as HTMLButtonElement).click();
        tick(500);
      }
      expect(api.retire).not.toHaveBeenCalled();
      expect(api.deleteDraft).not.toHaveBeenCalled();
    }));

    it('Delete asks first, then goes to the list without asking to leave', fakeAsync(() => {
      open('piqi.patient', '1.2.0');
      choose('delete');
      expect(popup()?.textContent).toContain('Delete draft v1.2.0?');
      expect(popup()?.textContent).toContain('piqi.patient · The draft is permanently removed. This can\'t be undone.');
      expect(popup()?.textContent).not.toContain('history');

      confirm();
      toasted('v1.2.0 deleted');
      expect(navigate).toHaveBeenCalledWith(['/rubrics-v2'], { replaceUrl: true });
      let answer: boolean | undefined;
      void Promise.resolve(fixture.componentInstance.canLeave()).then(a => answer = a);
      tick();
      expect(answer).toBeTrue();
    }));

    it('Delete of a rubric\'s only version says the rubric goes with it, then opens the list', fakeAsync(() => {
      open('piqi.labs', '0.1.0');
      choose('delete');
      expect(popup()?.textContent).toContain('This is the only version, so the whole rubric is deleted. This can\'t be undone.');
      confirm();
      toasted('piqi.labs deleted');
      expect(navigate).toHaveBeenCalledWith(['/rubrics-v2'], { replaceUrl: true });
    }));

    it('Delete keeps a draft someone saved again, and says so', fakeAsync(() => {
      open('piqi.patient', '1.2.0');
      api.changeBehindTheScenes('piqi.patient', '1.2.0');
      choose('delete');
      confirm();
      toasted('Someone saved this draft after you opened it, so it wasn\'t deleted. Showing their version.');
      expect(navigate).not.toHaveBeenCalled();
    }));
  });
});
