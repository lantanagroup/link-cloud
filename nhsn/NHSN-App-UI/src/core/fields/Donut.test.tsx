import {render, screen} from '@testing-library/react';
import {describe, expect, it} from 'vitest';
import {Donut, donutArcs} from './Donut';
import {VIZ_TONE} from '../shared/appConstants';

const SEGMENTS = [
  {label: 'Passed', value: 3, tone: VIZ_TONE.PASSED},
  {label: 'Failed', value: 1, tone: VIZ_TONE.FAILED}
];

describe('donutArcs', () => {
  it('splits the circle by value, each arc starting where the last ended', () => {
    expect(donutArcs(SEGMENTS, 100).map(({length, offset}) => ({length, offset}))).toEqual([
      {length: 75, offset: -0},
      {length: 25, offset: -75}
    ]);
  });

  it('draws nothing when every value is zero', () => {
    expect(donutArcs([{...SEGMENTS[0], value: 0}], 100)[0].length).toBe(0);
  });
});

describe('Donut', () => {
  it('is one image named by the caller, with a visible legend', () => {
    render(<Donut segments={SEGMENTS} ariaLabel="Results: 3 passed, 1 failed" centerValue="4" centerLabel="measures" />);
    expect(screen.getByRole('img', {name: 'Results: 3 passed, 1 failed'})).toBeTruthy();
    expect(screen.getByText('Failed')).toBeTruthy();
  });
});
