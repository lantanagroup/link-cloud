import { TestBed } from '@angular/core/testing';
import { FilterMenuComponent, matching, menuPlace, toggleValue } from './filter-menu.component';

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

  it('enables Done only while the ticks differ from the filter in use', () => {
    const fixture = TestBed.createComponent(FilterMenuComponent);
    fixture.componentRef.setInput('label', 'Status');
    fixture.componentRef.setInput('heading', 'Show');
    fixture.componentRef.setInput('options', order.map(value => ({ value, label: value })));
    fixture.componentRef.setInput('selected', ['RETIRED', 'DRAFT']);
    const menu = fixture.componentInstance;
    const done = () => {
      fixture.detectChanges();
      return fixture.nativeElement.querySelector('.filter-menu__done') as HTMLButtonElement;
    };
    menu.toggleOpen();
    expect(done().disabled).withContext('just opened').toBeTrue();
    menu.setChecked('DRAFT', false);
    expect(done().disabled).withContext('changed').toBeFalse();
    menu.setChecked('DRAFT', true);
    expect(done().disabled).withContext('changed back, in another order').toBeTrue();
    menu.draft.set([]);
    expect(done().disabled).withContext('cleared').toBeFalse();
    done().click();
    expect(menu.selected()).toEqual([]);
    menu.toggleOpen();
    expect(done().disabled).withContext('opened again').toBeTrue();
  });

  it('opens under the header, kept inside the window', () => {
    expect(menuPlace(new DOMRect(100, 50, 80, 30), 1200)).toEqual({ top: 88, left: 94 });
    expect(menuPlace(new DOMRect(1100, 50, 80, 30), 1200)).toEqual({ top: 88, left: 942 });
  });
});
