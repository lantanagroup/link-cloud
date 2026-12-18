import { findIssues, newDefinition } from '../rubric-draft';
import { SAMPLE_DEFINITION, importTarget, rubricIdFrom } from './new-rubric-panel.component';

describe('new rubric panel import', () => {
  const definition = { ...newDefinition(), id: 'labs', semver: '2.0.0' };

  it('opens a new rubric, or a new version of one, in the editor', () => {
    expect(importTarget({ valid: true, errors: [], definition })).toEqual({ path: ['/rubrics-v2', '-', 'new'] });
    expect(importTarget({ valid: false, errors: ['checks: required'], definition, rubricExists: true }))
      .toEqual({ path: ['/rubrics-v2', '-', 'new'] });
  });

  it('refuses text that is not a rubric, and a version already saved', () => {
    expect(importTarget({ valid: false, errors: ['not YAML'] })).toEqual({ error: 'not YAML' });
    expect('error' in importTarget({ valid: true, errors: [], definition, existingStatus: 'DRAFT' })).toBeTrue();
    expect(importTarget({ valid: true, errors: [], definition, existingStatus: 'PUBLISHED' }))
      .toEqual({ error: 'Version 2.0.0 of labs is published and cannot be changed. Use a new version number.' });
  });

  it('offers a sample that the editor accepts as it is', () => {
    expect(findIssues(SAMPLE_DEFINITION)).toEqual([]);
  });
});

describe('new rubric panel copy', () => {
  it('turns the new rubric name into an id', () => {
    expect(rubricIdFrom('  ACH Monthly MedicationRequest — Lite ')).toBe('ach-monthly-medicationrequest-lite');
    expect(rubricIdFrom('--')).toBe('');
  });
});
