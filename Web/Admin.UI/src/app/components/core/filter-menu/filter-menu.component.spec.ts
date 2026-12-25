import { matching, menuPlace, toggleValue } from './filter-menu.component';

describe('filter menu', () => {
  const order = ['DRAFT', 'PUBLISHED', 'RETIRED'];

  it('keeps ticked values in the options order', () => {
    expect(toggleValue(order, ['RETIRED'], 'DRAFT', true)).toEqual(['DRAFT', 'RETIRED']);
  });

  it('drops an unticked value', () => {
    expect(toggleValue(order, ['DRAFT', 'RETIRED'], 'DRAFT', false)).toEqual(['RETIRED']);
  });

  it('keeps the options whose label holds the search, whatever its case', () => {
    const owners = ['QA team', 'arun', 'testdd'].map(o => ({ value: o, label: o }));
    expect(matching(owners, ' qa ').map(o => o.value)).toEqual(['QA team']);
    expect(matching(owners, '')).toBe(owners);
  });

  it('opens under the header, kept inside the window', () => {
    expect(menuPlace(new DOMRect(100, 50, 80, 30), 1200)).toEqual({ top: 88, left: 94 });
    expect(menuPlace(new DOMRect(1100, 50, 80, 30), 1200)).toEqual({ top: 88, left: 942 });
  });
});
