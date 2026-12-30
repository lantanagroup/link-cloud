import {describe, expect, it} from 'vitest';
import {sha256Hex} from './sha256Hex';

describe('sha256Hex', () => {
  it('gives the upper-case SHA-256 of the text', async () => {
    expect(await sha256Hex('abc')).toBe('BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD');
  });
});
