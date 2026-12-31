import { DestroyRef, Directive, ElementRef, inject, input, NgZone, Renderer2 } from '@angular/core';
import { MatTooltip } from '@angular/material/tooltip';

import { TooltipDirective } from '../tooltip/tooltip.directive';

/** The text an element shows: what is typed in a box, otherwise its own text. */
export function shownText(element: HTMLElement): string {
  const text = element instanceof HTMLInputElement || element instanceof HTMLTextAreaElement ? element.value : element.textContent;
  return (text ?? '').trim();
}

/** Whether the element is too small for its text, so part of it is hidden (scrolled away or cut with an ellipsis). */
export function isCut(element: HTMLElement): boolean {
  return element instanceof HTMLTextAreaElement
    ? element.scrollHeight > element.clientHeight
    : element.scrollWidth > element.clientWidth;
}

/**
 * Shows the whole text on hover, in the app's tooltip, when the box or label is too narrow for it. Text that fits
 * gets no tooltip, or the hint given. Works on text boxes (their value) and on any element cut with an ellipsis.
 * It knows nothing about any feature.
 *
 * <input appFullTextTitle [value]="name">
 * <button class="name" appFullTextTitle>{{ name }}</button>
 * <input [appFullTextTitle]="'Click to rename'" [value]="title">   the hint shows while the title fits
 *
 * The size is measured on hover only, outside change detection, so hovering re-renders nothing.
 */
@Directive({ selector: '[appFullTextTitle]', hostDirectives: [TooltipDirective] })
export class FullTextTitleDirective {
  /** The tooltip while the text fits, such as a hint; none when empty. */
  readonly appFullTextTitle = input<string | null | undefined>('');

  private readonly element: HTMLElement = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly tooltip = inject(MatTooltip);

  constructor() {
    const zone = inject(NgZone), renderer = inject(Renderer2), destroyRef = inject(DestroyRef);
    const listen = (event: string, handler: () => void) =>
      destroyRef.onDestroy(zone.runOutsideAngular(() => renderer.listen(this.element, event, handler)));
    listen('mouseenter', () => this.update());
    // typing changes what the tooltip says, so it goes, as the browser's does
    listen('mouseleave', () => this.clear());
    listen('input', () => this.clear());
  }

  /** Shows the tooltip for the text as it is now; runs as the pointer arrives. */
  update(): void {
    const text = shownText(this.element);
    this.tooltip.message = text && isCut(this.element) ? text : this.appFullTextTitle() || '';
    // the tooltip only starts listening once it has text, so the first hover has to open it
    this.tooltip.show();
  }

  private clear(): void {
    this.tooltip.hide(0);
    this.tooltip.message = '';
  }
}
