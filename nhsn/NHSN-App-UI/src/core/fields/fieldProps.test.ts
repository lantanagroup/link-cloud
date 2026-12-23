import {describe, expect, it} from 'vitest';
import {describedBy} from './fieldProps';

describe('describedBy', () => {
  it('joins the ids that are present', () => {
    expect(describedBy('a-hint', false, undefined, 'a-message')).toBe('a-hint a-message');
  });

  it('is undefined when none are, so no empty attribute is written', () => {
    expect(describedBy(false, undefined, '')).toBeUndefined();
  });
});
