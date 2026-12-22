import { IRubricDefinition } from '../../../../interfaces/validation/rubric.interface';
import { importProblems, intoDraft, keptOwnIds, readErrors } from './import';

describe('import into draft', () => {
  const draft = { id: 'piqi.patient', semver: '1.2.0' };
  const imported = (more: Partial<IRubricDefinition> = {}): IRubricDefinition => ({
    id: 'other.rubric', semver: '3.0.0', title: 'Imported', owner: 'qa', dimensions: ['COMPLETENESS'],
    scoringPolicy: { type: 'piqi-dimension-scorecard', rollup: 'worst-of' },
    checks: [{ id: 'has-name', type: 'COMPLETENESS', dimension: 'COMPLETENESS', severityOverride: 'WARNING', parameters: { expression: 'Patient.name.exists()' } }],
    ...more
  });

  it('takes everything but the id and version, which stay the draft\'s', () => {
    const result = intoDraft(draft, imported());
    expect(result.id).toBe('piqi.patient');
    expect(result.semver).toBe('1.2.0');
    expect(result.title).toBe('Imported');
    expect(result.dimensions).toEqual(['COMPLETENESS']);
    expect(result.checks.map(check => check.id)).toEqual(['has-name']);
    expect(keptOwnIds(draft, imported())).toBeTrue();
    expect(keptOwnIds(draft, imported({ id: 'piqi.patient', semver: '1.2.0' }))).toBeFalse();
  });

  it('lists what would need fixing in the editor\'s words, and nothing for a clean definition', () => {
    expect(importProblems(intoDraft(draft, imported()), null)).toEqual([]);
    const messages = importProblems(intoDraft(draft, imported({ dimensions: [], checks: [] })), null).map(issue => issue.message);
    expect(messages).toContain('Select at least one dimension this checklist scores');
    expect(messages).toContain('Add at least one check');
  });

  it('does not ask a numeric scoring type for a roll-up', () => {
    const numeric = imported({ scoringPolicy: { type: 'piqi-numeric-dimension-scorecard' } });
    expect(importProblems(intoDraft(draft, numeric), null).map(issue => issue.field)).not.toContain('scoringPolicy.rollup');
  });

  it('adds the service\'s findings, first and without codes, but none about the id or version', () => {
    const problems = importProblems(intoDraft(draft, imported()), null, [
      'NUMERIC_VALUE_INVALID: checks[has-name].parameters.expression: is not valid FHIRPath',
      'semver: must be greater than 1.0.0',
      'id: is taken'
    ]);
    expect(problems.map(issue => issue.message)).toEqual(['is not valid FHIRPath']);
    expect(problems[0].checkIndex).toBe(0);
  });

  it('words a refusal without the service\'s codes', () => {
    expect(readErrors(['MALFORMED_PAYLOAD: Malformed YAML rubric payload', 'bad indent'])).toBe('Malformed YAML rubric payload; bad indent');
  });
});
