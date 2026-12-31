import { fakeAsync, TestBed, tick } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';

import { RubricService } from '../../../services/gateway/validation/rubric.service';
import { newDefinition } from '../rubric-draft';
import { importTarget, NewRubricPanelComponent } from './new-rubric-panel.component';

describe('new rubric panel import', () => {
  const definition = { ...newDefinition(), id: 'labs', semver: '2.0.0' };

  it('opens a new rubric in the editor, problems and all', () => {
    expect(importTarget({ valid: true, errors: [], definition, rubricExists: false })).toEqual({ path: ['/rubrics-v2', '-', 'new'] });
    expect(importTarget({ valid: false, errors: ['checks: required'], definition })).toEqual({ path: ['/rubrics-v2', '-', 'new'] });
  });

  it('refuses text that is not a rubric, and any id that already exists, whatever the version', () => {
    const exists = { error: 'A rubric with the id “labs” already exists. Change the id in the file, or open labs and create a new version there.' };
    expect(importTarget({ valid: false, errors: ['not YAML'] })).toEqual({ error: 'not YAML' });
    expect(importTarget({ valid: true, errors: [], definition, rubricExists: true })).toEqual(exists);
    expect(importTarget({ valid: false, errors: ['checks: required'], definition, rubricExists: true })).toEqual(exists);
    expect(importTarget({ valid: true, errors: [], definition, existingStatus: 'PUBLISHED' })).toEqual(exists);
  });
});

describe('new rubric panel copy', () => {
  it('searches as the id is typed, and asks nothing more when a rubric found is picked', fakeAsync(() => {
    const service = jasmine.createSpyObj<RubricService>('RubricService', ['searchCopySources']);
    service.searchCopySources.and.returnValue(of([{ rubricId: 'labs-dq', versions: [{ semver: '1.1.0', description: 'Labs' }, { semver: '1.0.0' }] }]));
    TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: RubricService, useValue: service }] });
    const panel = TestBed.runInInjectionContext(() => TestBed.createComponent(NewRubricPanelComponent)).componentInstance;

    panel.searchSources('lab');
    tick(300);
    expect(service.searchCopySources).toHaveBeenCalledOnceWith('lab');

    panel.searchSources('labs-dq');
    tick(300);
    expect(service.searchCopySources).toHaveBeenCalledTimes(1);
    expect(panel.copySource?.versions).toEqual([{ semver: '1.1.0', description: 'Labs' }, { semver: '1.0.0' }]);

    panel.copyVersion = '1.1.0';
    expect(panel.copyDescription).toBe('Labs');
    panel.copyVersion = '1.0.0';
    expect(panel.copyDescription).toBeUndefined();
  }));
});
