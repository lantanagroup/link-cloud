import { findIssues } from '../rubric-draft';
import { definitionFormat, SAMPLE_DEFINITION, SAMPLE_DEFINITION_TEXT } from './definition-file';

describe('definition file', () => {
  it('tells YAML from JSON by the file name, or else by the first character', () => {
    expect(definitionFormat('id: x', 'rubric.json')).toBe('json');
    expect(definitionFormat('{"id":"x"}', 'rubric.yml')).toBe('yaml');
    expect(definitionFormat('{"id":"x"}', 'rubric.YAML')).toBe('yaml');
    expect(definitionFormat('  {"id":"x"}')).toBe('json');
    expect(definitionFormat('[]')).toBe('json');
    expect(definitionFormat('id: x\nsemver: 1.0.0')).toBe('yaml');
  });

  it('offers a sample that the editor accepts as it is', () => {
    expect(findIssues(SAMPLE_DEFINITION)).toEqual([]);
    expect(JSON.parse(SAMPLE_DEFINITION_TEXT)).toEqual(SAMPLE_DEFINITION);
  });
});
