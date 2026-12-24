import { Component, ElementRef, inject, input, model, signal } from '@angular/core';

export interface FilterOption {
  value: string;
  label: string;
}

/** The chosen values with one ticked or unticked, kept in the options' order. */
const MENU_WIDTH = 250;

/** Where the menu opens: under the header, kept inside the window. */
export function menuPlace(header: DOMRect, windowWidth: number): { top: number; left: number } {
  return { top: header.bottom + 8, left: Math.max(8, Math.min(header.left - 6, windowWidth - MENU_WIDTH - 8)) };
}

export function toggleValue(order: string[], chosen: string[], value: string, on: boolean): string[] {
  return order.filter(item => item === value ? on : chosen.includes(item));
}

/**
 * A table header that opens a checklist filter. Ticks go to a working copy: `selected` changes only on Done,
 * and closing the menu any other way drops them.
 */
@Component({
  selector: 'app-filter-menu',
  templateUrl: './filter-menu.component.html',
  styleUrl: './filter-menu.component.scss',
  host: { '(document:keydown.escape)': 'open.set(false)' }
})
export class FilterMenuComponent {
  /** The header's text. */
  readonly label = input.required<string>();
  /** The line above the options, such as "Show rubrics with". */
  readonly heading = input.required<string>();
  readonly options = input.required<FilterOption[]>();
  readonly selected = model.required<string[]>();

  readonly open = signal(false);
  readonly draft = signal<string[]>([]);
  /** Fixed to the window, so a table's scrolling box (a short table) cannot cut the menu off. */
  readonly place = signal({ top: 0, left: 0 });
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  toggleOpen(): void {
    this.draft.set([...this.selected()]);
    this.place.set(menuPlace(this.host.nativeElement.getBoundingClientRect(), window.innerWidth));
    this.open.update(open => !open);
  }

  setChecked(value: string, on: boolean): void {
    this.draft.update(chosen => toggleValue(this.options().map(option => option.value), chosen, value, on));
  }

  selectAll(): void {
    this.draft.set(this.options().map(option => option.value));
  }

  apply(): void {
    this.selected.set(this.draft());
    this.open.set(false);
  }
}
