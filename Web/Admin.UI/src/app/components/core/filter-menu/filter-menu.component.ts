import { Component, computed, ElementRef, inject, input, model, signal, viewChild } from '@angular/core';
import { TooltipDirective } from '../tooltip/tooltip.directive';

export interface FilterOption {
  value: string;
  label: string;
}

const MENU_WIDTH = 250;
/** More options than this get a search box, as the FHIR resource picker has. */
const SEARCH_FROM = 8;

/** Where the menu opens: under the header, kept inside the window. */
export function menuPlace(header: DOMRect, windowWidth: number): { top: number; left: number } {
  return { top: header.bottom + 8, left: Math.max(8, Math.min(header.left - 6, windowWidth - MENU_WIDTH - 8)) };
}

/** The options whose label holds the search, whatever its case. */
export function matching(options: FilterOption[], query: string): FilterOption[] {
  const q = query.trim().toLowerCase();
  return q ? options.filter(option => option.label.toLowerCase().includes(q)) : options;
}

/** The chosen values with one ticked or unticked, kept in the options' order. */
export function toggleValue(order: string[], chosen: string[], value: string, on: boolean): string[] {
  return order.filter(item => item === value ? on : chosen.includes(item));
}

/**
 * A table header that opens a checklist filter. Ticks go to a working copy: `selected` changes only on Done,
 * and closing the menu any other way drops them.
 */
@Component({
  selector: 'app-filter-menu',
  imports: [TooltipDirective],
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
  readonly query = signal('');
  readonly searchable = computed(() => this.options().length > SEARCH_FROM);
  readonly shown = computed(() => matching(this.options(), this.query()));
  /** Every option on screen is ticked, so Select all has nothing to add. */
  readonly allShownChosen = computed(() => this.shown().every(option => this.draft().includes(option.value)));
  /** The ticks differ from the filter in use, whatever their order, so Done has something to apply. */
  readonly changed = computed(() => this.draft().length !== this.selected().length || this.draft().some(value => !this.selected().includes(value)));
  private readonly search = viewChild<ElementRef<HTMLInputElement>>('search');
  /** Fixed to the window, so a table's scrolling box (a short table) cannot cut the menu off. */
  readonly place = signal({ top: 0, left: 0 });
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  toggleOpen(): void {
    this.draft.set([...this.selected()]);
    this.query.set('');
    setTimeout(() => this.search()?.nativeElement.focus());
    this.place.set(menuPlace(this.host.nativeElement.getBoundingClientRect(), window.innerWidth));
    this.open.update(open => !open);
  }

  setChecked(value: string, on: boolean): void {
    this.draft.update(chosen => toggleValue(this.options().map(option => option.value), chosen, value, on));
  }

  /** Ticks every option on screen: all of them, or the ones the search keeps. */
  selectAll(): void {
    const shown = new Set(this.shown().map(option => option.value));
    this.draft.update(chosen => this.options().map(option => option.value).filter(value => chosen.includes(value) || shown.has(value)));
  }

  apply(): void {
    this.selected.set(this.draft());
    this.open.set(false);
  }
}
