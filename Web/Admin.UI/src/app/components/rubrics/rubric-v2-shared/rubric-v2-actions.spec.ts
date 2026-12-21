import { editorMenuSections, RubricMenuSection, rowMenuSections } from './rubric-v2-actions';

const actions = (sections: RubricMenuSection[]) => sections.map(section => section.map(item => item.action));

describe('editorMenuSections', () => {
  it('gives a draft all three groups, with Import, Retire and Delete', () => {
    expect(actions(editorMenuSections({ status: 'DRAFT', versionCount: 2 }))).toEqual([
      ['history', 'compare'],
      ['import', 'export-yaml', 'export-json', 'copy'],
      ['retire', 'delete']
    ]);
  });

  it('lets a published version be retired but not deleted or imported into', () => {
    expect(actions(editorMenuSections({ status: 'PUBLISHED', versionCount: 2 }))).toEqual([
      ['history', 'compare'],
      ['export-yaml', 'export-json', 'copy'],
      ['retire']
    ]);
  });

  it('offers a retired version neither Retire nor Delete: the service keeps it for the record', () => {
    expect(editorMenuSections({ status: 'RETIRED', versionCount: 2 }).length).toBe(2);
    expect(actions(editorMenuSections({ status: 'RETIRED', versionCount: 2 })).flat()).not.toContain('delete');
  });

  it('offers Compare only when there is another version to compare with', () => {
    expect(actions(editorMenuSections({ status: 'DRAFT', versionCount: 1 }))[0]).toEqual(['history']);
  });

  it('gives an unsaved new rubric only the file group', () => {
    expect(actions(editorMenuSections({ status: 'DRAFT', versionCount: 0, isNew: true }))).toEqual([
      ['import', 'export-yaml', 'export-json', 'copy']
    ]);
  });

  it('marks only the actions that end a version as danger', () => {
    const danger = editorMenuSections({ status: 'DRAFT', versionCount: 2 }).flat().filter(i => i.danger).map(i => i.action);
    expect(danger).toEqual(['retire', 'delete']);
  });
});

describe('rowMenuSections', () => {
  it('offers New version from a published version', () => {
    expect(actions(rowMenuSections({ status: 'PUBLISHED', versionCount: 3 }))).toEqual([['new-version', 'duplicate', 'history', 'compare']]);
  });

  it('leaves out New version and Compare for a lone draft', () => {
    expect(actions(rowMenuSections({ status: 'DRAFT', versionCount: 1 }))).toEqual([['duplicate', 'history']]);
  });
});
