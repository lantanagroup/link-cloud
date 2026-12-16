import { CdkDrag, CdkDragDrop, CdkDropList, moveItemInArray } from '@angular/cdk/drag-drop';
import { Component, computed, input, model, signal } from '@angular/core';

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

/** The keys with the one at `from` dropped at `to`; a drop among the hidden columns, after the shown ones, lands last. */
export function dropKey(keys: string[], from: number, to: number): string[] {
  const moved = [...keys];
  moveItemInArray(moved, from, Math.min(to, keys.length - 1));
  return moved;
}

/**
 * A button that opens a menu to show, hide and order a table's columns. Changes go to a working copy;
 * `shown` changes only on Apply.
 */
@Component({
  selector: 'app-column-picker',
  imports: [CdkDrag, CdkDropList],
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
  readonly draft = signal<string[]>([]);
  /** Shown columns in their order, then the hidden ones. */
  readonly rows = computed(() => {
    const draft = this.draft();
    const byKey = new Map(this.columns().map(column => [column.key, column]));
    return [...draft, ...this.columns().map(column => column.key).filter(key => !draft.includes(key))]
      .filter(key => byKey.has(key))
      .map(key => ({ ...byKey.get(key)!, on: draft.includes(key), index: draft.indexOf(key) }));
  });
  readonly changed = computed(() => this.draft().join() !== this.shown().join());
  readonly isDefault = computed(() => this.draft().join() === this.defaults().join());

  toggleOpen(): void {
    this.draft.set([...this.shown()]);
    this.open.update(open => !open);
  }

  setShown(key: string, on: boolean): void {
    this.draft.update(keys => on ? [...keys, key] : keys.filter(k => k !== key));
  }

  move(key: string, by: -1 | 1): void {
    this.draft.update(keys => moveKey(keys, key, by));
  }

  drop(event: CdkDragDrop<unknown>): void {
    this.draft.update(keys => dropKey(keys, event.previousIndex, event.currentIndex));
  }

  reset(): void {
    this.draft.set([...this.defaults()]);
  }

  apply(): void {
    this.shown.set(this.draft());
    this.open.set(false);
  }
}
