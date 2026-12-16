import { IRubricSummary, IRubricVersionSummary } from '../../../interfaces/validation/rubric.interface';
import { loadFonts, listQuery, pageFilter, statusText, versionUpdated } from './rubric-list-v2.component';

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
  it('asks the API for the page, the search, one status and the sort', () => {
    expect(listQuery(2, 10, '  labs ', ['DRAFT'], null)).toEqual({
      page: 1, size: 10, search: 'labs', status: 'DRAFT', allVersions: true, sortBy: 'updatedAt', sortDirection: 'desc'
    });
    const query = listQuery(1, 25, '', ['DRAFT', 'RETIRED'], { key: 'created', dir: 'asc' });
    expect(query.search).toBeUndefined();
    expect(query.status).toBeUndefined();
    expect([query.sortBy, query.sortDirection]).toEqual(['createdAt', 'asc']);
  });

  it('filters the page on two or more statuses, leaving one status to the API', () => {
    expect(ids(pageFilter(rubrics, ['PUBLISHED'], []))).toEqual(['labs', 'vitals']);
    expect(ids(pageFilter(rubrics, ['PUBLISHED', 'DRAFT'], []))).toEqual(['labs']);
  });

  it('filters dimensions on the latest version only', () => {
    expect(ids(pageFilter(rubrics, [], ['TERMINOLOGY']))).toEqual(['labs']);
    expect(ids(pageFilter(rubrics, [], ['CURRENCY', 'CONFORMANCE']))).toEqual(['labs', 'vitals']);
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

  it('adds the font stylesheet once', () => {
    const doc = document.implementation.createHTMLDocument();
    loadFonts(doc, 'https://fonts.example/css');
    loadFonts(doc, 'https://fonts.example/css');
    expect(doc.head.querySelectorAll('link[rel="stylesheet"]').length).toBe(1);
  });
});
