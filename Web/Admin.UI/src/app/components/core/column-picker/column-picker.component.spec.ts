import { moveKey } from './column-picker.component';

describe('moveKey', () => {
  it('swaps a key with its neighbour', () => {
    expect(moveKey(['a', 'b', 'c'], 'b', -1)).toEqual(['b', 'a', 'c']);
    expect(moveKey(['a', 'b', 'c'], 'b', 1)).toEqual(['a', 'c', 'b']);
  });

  it('leaves the keys alone at either end or for an unknown key', () => {
    const keys = ['a', 'b'];
    expect(moveKey(keys, 'a', -1)).toBe(keys);
    expect(moveKey(keys, 'b', 1)).toBe(keys);
    expect(moveKey(keys, 'x', 1)).toBe(keys);
  });
});
