import { CdkDrag, CdkDragDrop, CdkDropList, moveItemInArray } from '@angular/cdk/drag-drop';
import { Component, computed, input, model, signal } from '@angular/core';
import { TooltipDirective } from '../tooltip/tooltip.directive';

export interface PickerColumn {
  key: string;
  label: string;
}

/** The keys with one moved a place earlier (-1) or later (1); unchanged at either end. */
export function moveKey(keys: string[], key: string, by: -1 | 1): string[] {
  const from = keys.indexOf(key), to = from + by;
  if (from < 0 || to < 0 || to >= keys.length) {
    return keys;
  }
  const moved = [...keys];
  [moved[from], moved[to]] = [moved[to], moved[from]];
  return moved;
}

/** The keys with the one at `from` dropped at `to`; a drop past the end lands last. */
export function dropKey(keys: string[], from: number, to: number): string[] {
  const moved = [...keys];
  moveItemInArray(moved, from, Math.min(to, keys.length - 1));
  return moved;
}

/**
 * `order` with the shown keys put, in `shown`'s order, into the places shown keys hold; hidden keys stay where they are.
 * So hiding, showing and reordering never move a column the user did not move.
 */
export function fillSlots(order: string[], shown: string[]): string[] {
  let next = 0;
  return order.map(key => shown.includes(key) ? shown[next++] : key);
}

/**
 * A button that opens a menu to show, hide and order a table's columns. Changes go to a working copy;
 * `shown` changes only on Done, which waits for a change.
 */
@Component({
  selector: 'app-column-picker',
  imports: [CdkDrag, CdkDropList, TooltipDirective],
  templateUrl: './column-picker.component.html',
  styleUrl: './column-picker.component.scss'
})
export class ColumnPickerComponent {
  /** The columns that can be shown or hidden. */
  readonly columns = input.required<PickerColumn[]>();
  /** Labels of the columns that are always shown, listed first and locked. */
  readonly fixed = input<string[]>([]);
  readonly defaults = input<string[]>([]);
  /** Keys of the shown columns, in order. */
  readonly shown = model.required<string[]>();

  readonly open = signal(false);
  /** Every column in the menu's order: ticking one only shows or hides it, so nothing else moves. */
  private readonly order = signal<string[]>([]);
  private readonly on = signal<string[]>([]);
  /** The working copy: the shown columns, in order. */
  readonly draft = computed(() => this.order().filter(key => this.on().includes(key)));
  readonly rows = computed(() => {
    const draft = this.draft(), on = this.on();
    const byKey = new Map(this.columns().map(column => [column.key, column]));
    return this.order().filter(key => byKey.has(key))
      .map(key => ({ ...byKey.get(key)!, on: on.includes(key), index: draft.indexOf(key) }));
  });
  private readonly allKeys = computed(() => this.columns().map(column => column.key));
  readonly changed = computed(() => this.draft().join() !== this.shown().join());
  readonly isDefault = computed(() => this.draft().join() === this.defaults().join());

  toggleOpen(): void {
    // the columns in their own order, the shown ones as the user arranged them
    this.order.set(fillSlots(this.allKeys(), this.shown()));
    this.on.set([...this.shown()]);
    this.open.update(open => !open);
  }

  setShown(key: string, on: boolean): void {
    this.on.update(keys => on ? [...keys, key] : keys.filter(k => k !== key));
  }

  move(key: string, by: -1 | 1): void {
    this.order.update(order => fillSlots(order, moveKey(this.draft(), key, by)));
  }

  drop(event: CdkDragDrop<unknown>): void {
    this.order.update(keys => dropKey(keys, event.previousIndex, event.currentIndex));
  }

  reset(): void {
    this.order.set(this.allKeys());
    this.on.set([...this.defaults()]);
  }

  apply(): void {
    this.shown.set(this.draft());
    this.open.set(false);
  }
}
