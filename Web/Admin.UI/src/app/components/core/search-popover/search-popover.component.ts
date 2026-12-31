import { Component, ElementRef, computed, effect, input, model, signal, viewChild } from '@angular/core';
import { TooltipDirective } from '../tooltip/tooltip.directive';

/**
 * A search button that opens its box in a popover under it, so the row it sits in keeps its size. A dot on
 * the button shows a search is on while the popover is closed.
 */
@Component({
  selector: 'app-search-popover',
  imports: [TooltipDirective],
  templateUrl: './search-popover.component.html',
  styleUrl: './search-popover.component.scss'
})
export class SearchPopoverComponent {
  readonly query = model('');
  /** How many results the query keeps; shown while there is a query. */
  readonly matchCount = input(0);
  /** What is searched, singular: "rubric" reads "3 rubrics match". */
  readonly noun = input('result');
  readonly label = input('Search');
  readonly placeholder = input('Search');
  /** Shown under the box until something is typed. */
  readonly hint = input('Type to filter the table');

  readonly open = signal(false);
  readonly matchText = computed(() => {
    const count = this.matchCount();
    return count === 1 ? `1 ${this.noun()} matches` : `${count} ${this.noun()}s match`;
  });

  private readonly field = viewChild<ElementRef<HTMLInputElement>>('field');
  private readonly toggle = viewChild.required<ElementRef<HTMLButtonElement>>('toggle');

  constructor() {
    effect(() => this.field()?.nativeElement.focus());
  }

  close(): void {
    if (this.open()) {
      this.open.set(false);
      this.toggle().nativeElement.focus();
    }
  }

  clear(): void {
    this.query.set('');
    this.field()?.nativeElement.focus();
  }
}
