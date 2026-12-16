import { newDefinition } from '../rubric-draft';
import { stepIssues } from './new-rubric-panel.component';

const fields = (issues: { field: string }[]) => issues.map(found => found.field);

describe('new rubric panel steps', () => {
  it('asks for an id and a version before anything else', () => {
    expect(fields(stepIssues({ ...newDefinition(), semver: '' }, 'name', []))).toEqual(['id', 'semver']);
  });

  it('refuses an id that is already taken', () => {
    const issues = stepIssues({ ...newDefinition(), id: 'labs' }, 'name', ['labs']);
    expect(fields(issues)).toEqual(['id']);
    expect(issues[0].message).toContain('already exists');
  });

  it('checks dimensions and scoring only on the scoring step', () => {
    const definition = { ...newDefinition(), id: 'labs', dimensions: [] };
    expect(stepIssues(definition, 'name', [])).toEqual([]);
    expect(fields(stepIssues(definition, 'scoring', []))).toEqual(['dimensions']);
  });
});
