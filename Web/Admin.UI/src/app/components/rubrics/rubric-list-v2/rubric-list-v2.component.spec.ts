import { IRubricSummary, IRubricVersionSummary } from '../../../interfaces/validation/rubric.interface';
import { filterRubrics, statusText, versionUpdated } from './rubric-list-v2.component';

function version(semver: string, status: IRubricVersionSummary['status'], extra: Partial<IRubricVersionSummary> = {}): IRubricVersionSummary {
  return { rubricVersionId: 1, rubricId: 'r', semver, status, checksum: 'c', ...extra };
}

const rubrics: IRubricSummary[] = [
  { rubricId: 'labs', title: 'Lab Results', owner: 'Lab', versions: [
    version('2.0.0', 'DRAFT', { dimensions: ['CONFORMANCE', 'TERMINOLOGY'] }),
    version('1.0.0', 'PUBLISHED', { dimensions: ['CONFORMANCE'] })] },
  { rubricId: 'vitals', title: 'Vitals', owner: 'QA', versions: [version('1.0.0', 'RETIRED', { dimensions: ['CURRENCY'] })] }
];
const ids = (list: IRubricSummary[]) => list.map(r => r.rubricId);

describe('rubric list v2', () => {
  it('finds rubrics by id, title, owner or version number', () => {
    expect(ids(filterRubrics(rubrics, 'vital', [], []))).toEqual(['vitals']);
    expect(ids(filterRubrics(rubrics, 'qa', [], []))).toEqual(['vitals']);
    expect(ids(filterRubrics(rubrics, '2.0.0', [], []))).toEqual(['labs']);
  });

  it('keeps a rubric with a version in any selected status', () => {
    expect(ids(filterRubrics(rubrics, '', ['PUBLISHED'], []))).toEqual(['labs']);
    expect(ids(filterRubrics(rubrics, '', ['PUBLISHED', 'RETIRED'], []))).toEqual(['labs', 'vitals']);
  });

  it('filters dimensions on the latest version only', () => {
    expect(ids(filterRubrics(rubrics, '', [], ['TERMINOLOGY']))).toEqual(['labs']);
    expect(ids(filterRubrics(rubrics, '', [], ['CURRENCY', 'CONFORMANCE']))).toEqual(['labs', 'vitals']);
  });

  it('says what a retired version was', () => {
    expect(statusText(version('1', 'RETIRED', { publishedAt: '2026-01-01' }))).toBe('Retired · was published');
    expect(statusText(version('1', 'RETIRED'))).toBe('Retired · was draft');
    expect(statusText(version('1', 'DRAFT'))).toBe('Draft');
  });

  it('dates a version by its newest lifecycle stamp', () => {
    expect(versionUpdated(version('1', 'RETIRED', { createdAt: '2026-01-01', publishedAt: '2026-02-01', retiredAt: '2026-03-01' })))
      .toBe('2026-03-01');
  });
});
