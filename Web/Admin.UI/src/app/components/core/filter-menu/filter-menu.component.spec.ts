import { toggleValue } from './filter-menu.component';

describe('filter menu', () => {
  const order = ['DRAFT', 'PUBLISHED', 'RETIRED'];

  it('keeps ticked values in the options order', () => {
    expect(toggleValue(order, ['RETIRED'], 'DRAFT', true)).toEqual(['DRAFT', 'RETIRED']);
  });

  it('drops an unticked value', () => {
    expect(toggleValue(order, ['DRAFT', 'RETIRED'], 'DRAFT', false)).toEqual(['RETIRED']);
  });
});
