import { newDefinition } from '../rubric-draft';
import { importTarget } from './new-rubric-panel.component';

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
