import {describe, expect, it} from 'vitest';
import {toPlanRows} from './reportingPlanRows';

describe('toPlanRows', () => {
  it('keeps one row per month and maps Daily and Monthly to their labels', () => {
    const rows = toPlanRows([
      {
        month: 'September',
        monthNumber: 9,
        year: 2026,
        measures: [
          {name: 'Glycemic Control Module', frequency: 'Monthly'},
          {name: 'Respiratory Pathogens Surveillance (RPS)', frequency: 'Daily'},
          {name: 'Something else', frequency: null}
        ]
      }
    ]);
    expect(rows).toHaveLength(1);
    expect(rows[0].key).toBe('2026-9');
    expect(rows[0].measures.map(measure => measure.typeKey)).toEqual(['monthly', 'daily', undefined]);
  });

  it('returns no rows for an empty plan', () => {
    expect(toPlanRows([])).toEqual([]);
  });
});
