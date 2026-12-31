import { fakeAsync, flushMicrotasks, TestBed, tick } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { of, throwError } from 'rxjs';

import { IRubricDefinition } from '../../../../interfaces/validation/rubric.interface';
import { FakeRubricEditorApi } from '../data/fake-rubric-editor-api';
import { RUBRIC_EDITOR_API } from '../data/rubric-editor-api';
import { RubricApiError } from '../../../../services/gateway/validation/rubric.service';
import { openImportDialog } from './import-dialog.component';

describe('ImportDialogComponent', () => {
  let dialog: MatDialog;
  let api: FakeRubricEditorApi;
  const panel = () => document.querySelector('rb-import-dialog') as HTMLElement;
  const box = () => panel().querySelector('#import-text') as HTMLTextAreaElement;
  const button = (label: string) =>
    Array.from(panel().querySelectorAll('button')).find(b => b.textContent?.trim() === label) as HTMLButtonElement;
  const draft: IRubricDefinition = {
    id: 'piqi.patient', semver: '1.2.0', dimensions: ['CONFORMANCE'], scoringPolicy: { type: 'piqi-dimension-status', rollup: 'worst-of' }, checks: []
  };
  const clean = {
    id: 'other', semver: '2.0.0', description: 'Imported', dimensions: ['COMPLETENESS'], scoringPolicy: { type: 'piqi-dimension-status', rollup: 'worst-of' },
    checks: [{ id: 'has-name', type: 'COMPLETENESS', dimension: 'COMPLETENESS', severityOverride: 'WARNING', parameters: { expression: 'Patient.name.exists()' } }]
  };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideNoopAnimations(), { provide: RUBRIC_EDITOR_API, useExisting: FakeRubricEditorApi }] });
    dialog = TestBed.inject(MatDialog);
    api = TestBed.inject(FakeRubricEditorApi);
  });
  afterEach(() => dialog.closeAll());

  function open(): { done: boolean; value?: IRubricDefinition } {
    const result: { done: boolean; value?: IRubricDefinition } = { done: false };
    openImportDialog(dialog, { draft, settings: null }).subscribe(value => Object.assign(result, { done: true, value }));
    TestBed.tick();
    return result;
  }

  function type(text: string): void {
    box().value = text;
    box().dispatchEvent(new Event('input'));
    TestBed.tick();
  }

  it('names the draft and says what an import replaces', fakeAsync(() => {
    open();
    expect(panel().textContent).toContain('Import into draft v1.2.0');
    expect(panel().textContent).toContain('Its id and version stay the same');
    tick(500);
  }));

  it('asks for a definition before reading anything', fakeAsync(() => {
    open();
    button('Load into draft').click();
    TestBed.tick();
    expect(panel().querySelector('.error')?.textContent).toContain('Paste a rubric definition first');
    tick(500);
  }));

  it('loads a definition with nothing to fix straight away', fakeAsync(() => {
    const result = open();
    type(JSON.stringify(clean));
    button('Load into draft').click();
    tick(300);
    expect(result.done).toBeTrue();
    expect(result.value?.description).toBe('Imported');
    tick(500);
  }));

  it('lists the problems first, then loads it anyway on the second press', fakeAsync(() => {
    const result = open();
    type(JSON.stringify({ ...clean, checks: [] }));
    button('Load into draft').click();
    tick(300);
    TestBed.tick();
    expect(result.done).toBeFalse();
    expect(panel().querySelector('.problems')?.textContent).toContain('This import has 1 issue');
    expect(panel().querySelector('.problems')?.textContent).toContain('Add at least one check');

    button('Load anyway').click();
    tick(500);
    expect(result.done).toBeTrue();
    expect(result.value?.checks).toEqual([]);
  }));

  it('asks again once the text changes after the problems were listed', fakeAsync(() => {
    open();
    type(JSON.stringify({ ...clean, checks: [] }));
    button('Load into draft').click();
    tick(300);
    TestBed.tick();
    type(JSON.stringify(clean).replace('Imported', 'Changed'));
    expect(panel().querySelector('.problems')).toBeNull();
    expect(button('Load into draft')).toBeTruthy();
    tick(500);
  }));

  it('says why text that is not a definition cannot be loaded', fakeAsync(() => {
    const result = open();
    type('{ not json');
    button('Load into draft').click();
    tick(300);
    TestBed.tick();
    expect(result.done).toBeFalse();
    expect(panel().querySelector('.error')?.textContent).toContain('The definition could not be read');
    tick(500);
  }));

  it('fills in the sample, and clears it', fakeAsync(() => {
    open();
    button('Load sample data').click();
    TestBed.tick();
    expect(box().value).toContain('"bundle-all-dimensions-v1"');
    button('Clear').click();
    TestBed.tick();
    expect(box().value).toBe('');
    tick(500);
  }));

  it('answers nothing when cancelled', fakeAsync(() => {
    const result = open();
    button('Cancel').click();
    tick(500);
    expect(result.done).toBeTrue();
    expect(result.value).toBeUndefined();
  }));

  it('sends an uploaded .yaml file to the service as YAML', fakeAsync(() => {
    // the fake reads JSON only, so it takes no format; the real one is told which the text is
    const read = spyOn(api, 'readDefinition').and.returnValue(of({ valid: true, errors: [], definition: clean as IRubricDefinition })) as jasmine.Spy;
    open();
    const input = panel().querySelector('input[type=file]') as HTMLInputElement;
    const file = new File(['id: other'], 'rubric.yaml');
    spyOn(file, 'text').and.resolveTo('id: other');
    Object.defineProperty(input, 'files', { value: [file], configurable: true });
    input.dispatchEvent(new Event('change'));
    flushMicrotasks();
    TestBed.tick();
    button('Load into draft').click();
    expect(read).toHaveBeenCalledWith('id: other', 'yaml');
    tick(500);
  }));

  it('lists what the service found even when the editor\'s own rules find nothing', fakeAsync(() => {
    spyOn(api, 'readDefinition').and.returnValue(of({
      valid: false, errors: ['NUMERIC_VALUE_INVALID: checks[has-name].parameters.expression: is not valid FHIRPath'], definition: clean as IRubricDefinition
    }));
    const result = open();
    type('id: other');
    button('Load into draft').click();
    TestBed.tick();
    expect(result.done).toBeFalse();
    const problems = panel().querySelector('.problems')?.textContent ?? '';
    expect(problems).toContain('is not valid FHIRPath');
    expect(problems).not.toContain('NUMERIC_VALUE_INVALID');
    expect(button('Load anyway')).toBeTruthy();
    tick(500);
  }));

  it('says why when the service cannot be reached, and lets you try again', fakeAsync(() => {
    spyOn(api, 'readDefinition').and.returnValue(throwError(() => new RubricApiError('The service is unavailable', 503)));
    open();
    type('id: other');
    button('Load into draft').click();
    TestBed.tick();
    expect(panel().querySelector('.error')?.textContent).toContain('The definition could not be read: The service is unavailable');
    expect(button('Load into draft').disabled).toBeFalse();
    tick(500);
  }));
});
