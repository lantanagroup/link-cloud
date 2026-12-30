import { TestBed } from '@angular/core/testing';
import { firstValueFrom, of } from 'rxjs';

import { IRubricSettings } from '../../../../interfaces/validation/rubric.interface';
import { RubricApiError, RubricService } from '../../../../services/gateway/validation/rubric.service';
import { HttpRubricEditorApi } from './http-rubric-editor-api';

describe('HttpRubricEditorApi', () => {
  let rubrics: jasmine.SpyObj<RubricService>;
  let api: HttpRubricEditorApi;

  beforeEach(() => {
    rubrics = jasmine.createSpyObj<RubricService>('RubricService', ['getSettings'], { settingsError: 'The Validation service could not be reached.' });
    TestBed.configureTestingModule({ providers: [{ provide: RubricService, useValue: rubrics }] });
    api = TestBed.inject(HttpRubricEditorApi);
  });

  it('passes the settings on as they came', async () => {
    const settings = { idMaxLength: 128 } as IRubricSettings;
    rubrics.getSettings.and.returnValue(of(settings));
    expect(await firstValueFrom(api.getSettings())).toBe(settings);
  });

  it('turns settings that could not be read into an error saying why', async () => {
    rubrics.getSettings.and.returnValue(of(null));
    const error = await firstValueFrom(api.getSettings()).catch(e => e);
    expect(error).toEqual(jasmine.any(RubricApiError));
    expect((error as RubricApiError).message).toBe('The Validation service could not be reached.');
  });
});
