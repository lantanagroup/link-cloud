import { CdkConnectedOverlay, CdkOverlayOrigin, ConnectedPosition } from '@angular/cdk/overlay';
import { Component, ElementRef, computed, input, model, signal, viewChild } from '@angular/core';

export interface DropdownOption {
  value: string;
  label: string;
}

/**
 * A button that opens a list to choose one value from, shown over the page so a dialog or a scrolling box does
 * not clip it. Arrow keys move through the list, Enter or a click chooses, Esc or Tab closes.
 */
@Component({
  selector: 'app-dropdown',
  imports: [CdkConnectedOverlay, CdkOverlayOrigin],
  templateUrl: './dropdown.component.html',
  styleUrl: './dropdown.component.scss'
})
export class DropdownComponent {
  readonly options = input.required<DropdownOption[]>();
  readonly value = model('');
  /** What is being chosen, read out with the current choice. */
  readonly label = input.required<string>();
  /** Lines the list up with the button's right edge, for a dropdown near the right of the screen. */
  readonly alignRight = input(false);

  readonly open = signal(false);
  /** The list is at least as wide as the button. */
  readonly width = signal(0);
  readonly current = computed(() => this.options().find(option => option.value === this.value())?.label ?? '');
  readonly positions = computed<ConnectedPosition[]>(() => {
    const x = this.alignRight() ? 'end' : 'start';
    return [
      { originX: x, originY: 'bottom', overlayX: x, overlayY: 'top', offsetY: 6 },
      { originX: x, originY: 'top', overlayX: x, overlayY: 'bottom', offsetY: -6 }
    ];
  });

  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  private readonly list = viewChild<ElementRef<HTMLElement>>('list');

  toggle(): void {
    this.width.set(this.trigger().nativeElement.offsetWidth);
    this.open.update(open => !open);
  }

  pick(value: string): void {
    this.value.set(value);
    this.close();
  }

  close(): void {
    this.open.set(false);
    this.trigger().nativeElement.focus();
  }

  /** A click on the button itself toggles it, so only clicks elsewhere close it here. */
  closeFromOutside(event: MouseEvent): void {
    if (!this.trigger().nativeElement.contains(event.target as Node)) {
      this.open.set(false);
    }
  }

  focusChosen(): void {
    // Once the list is drawn.
    setTimeout(() => (this.items().find(item => item.getAttribute('aria-selected') === 'true') ?? this.items()[0])?.focus());
  }

  onKeydown(event: KeyboardEvent): void {
    const items = this.items(), at = items.indexOf(document.activeElement as HTMLElement);
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      items[(at + (event.key === 'ArrowDown' ? 1 : -1) + items.length) % items.length]?.focus();
    } else if (event.key === 'Home' || event.key === 'End') {
      event.preventDefault();
      items[event.key === 'Home' ? 0 : items.length - 1]?.focus();
    } else if (event.key === 'Escape') {
      // Kept from the dialog underneath, which would close too.
      event.preventDefault();
      event.stopPropagation();
      this.close();
    } else if (event.key === 'Tab') {
      this.open.set(false);
    }
  }

  private items(): HTMLElement[] {
    return Array.from(this.list()?.nativeElement.querySelectorAll<HTMLElement>('[role="option"]') ?? []);
  }
}
