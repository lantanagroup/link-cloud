import { IRubricSearchVersion } from '../../../interfaces/validation/rubric.interface';
import { listColumns, loadFonts, rubricKpis, searchRequest, statusText } from './rubric-list-v2.component';

function version(semver: string, status: IRubricSearchVersion['status'], extra: Partial<IRubricSearchVersion> = {}): IRubricSearchVersion {
  return { rubricVersionId: 1, semver, status, ...extra };
}

describe('rubric list v2', () => {
  it('sends the page, the search, every filter and the sort to the API', () => {
    expect(searchRequest(2, 10, '  labs ', ['DRAFT', 'RETIRED'], ['TERMINOLOGY'], { key: 'rubricTitle', dir: 'asc' })).toEqual({
      page: 1, size: 10, search: 'labs', status: ['DRAFT', 'RETIRED'], dimension: ['TERMINOLOGY'], sort: 'rubricTitle,asc'
    });
    expect(searchRequest(1, 25, '', [], [], null)).toEqual({
      page: 0, size: 25, search: undefined, status: undefined, dimension: undefined, sort: undefined
    });
  });

  it('takes the optional columns from the settings, in their order, and nothing without them', () => {
    const column = (name: string, isOptional: boolean) => ({ name, label: name, isFilterable: false, isSortable: false, isOptional });
    const settings = { rubricListColumns: [column('rubricTitle', false), column('status', true), column('newField', true), column('actions', false)] };
    expect(listColumns(settings as never).map(c => [c.key, c.width])).toEqual([['status', 170], ['newField', 150]]);
    expect(listColumns(null)).toEqual([]);
  });

  it('fills the KPI cards from the status counts, missing statuses as zero', () => {
    expect(rubricKpis({ DRAFT: 14, PUBLISHED: 2, RETIRED: 1 }).map(kpi => kpi.value)).toEqual([17, 14, 2, 1]);
    expect(rubricKpis({ DRAFT: 3 }).map(kpi => kpi.value)).toEqual([3, 3, 0, 0]);
  });

  it('says what a retired version was', () => {
    expect(statusText(version('1', 'RETIRED', { retiredFrom: 'PUBLISHED' }))).toBe('Retired · was published');
    expect(statusText(version('1', 'RETIRED', { retiredFrom: 'DRAFT' }))).toBe('Retired · was draft');
    expect(statusText(version('1', 'DRAFT'))).toBe('Draft');
  });

  it('adds the font stylesheet once', () => {
    const doc = document.implementation.createHTMLDocument();
    loadFonts(doc, 'https://fonts.example/css');
    loadFonts(doc, 'https://fonts.example/css');
    expect(doc.head.querySelectorAll('link[rel="stylesheet"]').length).toBe(1);
  });
});
