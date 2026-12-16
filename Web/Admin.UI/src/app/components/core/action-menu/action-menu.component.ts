import { Component, ElementRef, ViewEncapsulation, input, signal, viewChild } from '@angular/core';

/**
 * A "⋯" button opening a menu of the items placed inside it (each with role="menuitem" and class
 * action-menu__item). The menu is fixed to the window so a scrolling table cannot clip it.
 */
@Component({
  selector: 'app-action-menu',
  templateUrl: './action-menu.component.html',
  styleUrl: './action-menu.component.scss',
  // Unscoped so the projected items take the menu's item style.
  encapsulation: ViewEncapsulation.None,
  host: { class: 'action-menu', '(window:resize)': 'close(false)' }
})
export class ActionMenuComponent {
  readonly label = input('More actions');

  readonly open = signal(false);
  /** Where the menu sits: below the button, or above it when there is no room below. */
  readonly place = signal<{ top?: number; bottom?: number; right: number }>({ right: 0 });

  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  private readonly menu = viewChild.required<ElementRef<HTMLElement>>('menu');

  toggle(): void {
    if (this.open()) {
      this.close(true);
      return;
    }
    const box = this.trigger().nativeElement.getBoundingClientRect();
    const right = window.innerWidth - box.right;
    // shortcut: assumes a menu of up to 220px when deciding to open upward; measure it if menus grow
    this.place.set(box.bottom + 226 > window.innerHeight ? { bottom: window.innerHeight - box.top + 6, right } : { top: box.bottom + 6, right });
    this.open.set(true);
    setTimeout(() => this.items()[0]?.focus());
  }

  close(refocus: boolean): void {
    if (!this.open()) {
      return;
    }
    this.open.set(false);
    if (refocus) {
      this.trigger().nativeElement.focus();
    }
  }

  /** Arrow keys move between the items, wrapping at either end; Escape and Tab close the menu. */
  onKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      this.close(true);
    } else if (event.key === 'Tab') {
      this.close(false);
    } else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      const items = this.items(), at = items.indexOf(document.activeElement as HTMLElement);
      items[(at + (event.key === 'ArrowDown' ? 1 : items.length - 1)) % items.length]?.focus();
    }
  }

  private items(): HTMLElement[] {
    return Array.from(this.menu().nativeElement.querySelectorAll<HTMLElement>('[role="menuitem"]:not([disabled])'));
  }
}
