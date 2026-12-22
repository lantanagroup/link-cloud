import {describe, expect, it} from 'vitest';
import {icons} from './icons';

describe('icons', () => {
  it('each has a four-number viewBox', () => {
    for (const {viewBox} of Object.values(icons)) {
      expect(viewBox.split(' ').map(Number).every(Number.isFinite)).toBe(true);
    }
  });
});
