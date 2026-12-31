import { TestBed } from '@angular/core/testing';

import { ColumnPickerComponent, dropKey, fillSlots, moveKey } from './column-picker.component';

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

describe('dropKey', () => {
  it('moves a key to where it was dropped', () => {
    expect(dropKey(['a', 'b', 'c'], 0, 2)).toEqual(['b', 'c', 'a']);
  });

  it('puts a key dropped among the hidden columns last', () => {
    expect(dropKey(['a', 'b'], 0, 4)).toEqual(['b', 'a']);
  });
});

describe('fillSlots', () => {
  it('puts the shown keys in their order into the shown places, leaving hidden ones where they are', () => {
    expect(fillSlots(['a', 'b', 'c', 'd'], ['c', 'a'])).toEqual(['c', 'b', 'a', 'd']);
    expect(fillSlots(['a', 'b'], [])).toEqual(['a', 'b']);
  });
});

describe('ColumnPickerComponent', () => {
  const open = (shown: string[]) => {
    const fixture = TestBed.createComponent(ColumnPickerComponent);
    fixture.componentRef.setInput('columns', ['a', 'b', 'c', 'd'].map(key => ({ key, label: key })));
    fixture.componentRef.setInput('defaults', ['a', 'b', 'c']);
    fixture.componentRef.setInput('shown', shown);
    const picker = fixture.componentInstance;
    picker.toggleOpen();
    fixture.detectChanges();
    return picker;
  };
  const doneDisabled = () => (document.querySelector('.column-picker__button--primary') as HTMLButtonElement).disabled;
  const rows = (picker: ColumnPickerComponent) => picker.rows().map(row => row.key + (row.on ? '' : '-'));

  it('enables Done only while the columns differ from the ones shown', () => {
    const picker = open(['a', 'b', 'c']);
    expect(doneDisabled()).withContext('just opened').toBeTrue();
    picker.setShown('b', false);
    TestBed.tick();
    expect(doneDisabled()).withContext('changed').toBeFalse();
    picker.setShown('b', true);
    TestBed.tick();
    expect(doneDisabled()).withContext('changed back').toBeTrue();
  });

  it('hides and shows a column without moving any column', () => {
    const picker = open(['a', 'b', 'c']);
    picker.setShown('b', false);
    expect(rows(picker)).toEqual(['a', 'b-', 'c', 'd-']);
    expect(picker.draft()).toEqual(['a', 'c']);
    picker.setShown('b', true);
    expect(picker.draft()).withContext('back in its own place, not last').toEqual(['a', 'b', 'c']);
    picker.setShown('d', true);
    expect(picker.draft()).toEqual(['a', 'b', 'c', 'd']);
  });

  it('keeps the user\'s order, moves only shown columns past each other, and resets to the default order', () => {
    const picker = open(['c', 'a']);
    expect(rows(picker)).toEqual(['c', 'b-', 'a', 'd-']);
    picker.move('a', -1);
    expect(picker.draft()).toEqual(['a', 'c']);
    expect(rows(picker)).toEqual(['a', 'b-', 'c', 'd-']);
    picker.reset();
    expect(picker.draft()).toEqual(['a', 'b', 'c']);
    expect(picker.isDefault()).toBeTrue();
  });
});
