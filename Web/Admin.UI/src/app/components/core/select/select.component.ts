import { ChangeDetectionStrategy, Component, ElementRef, computed, input, output, viewChild } from '@angular/core';
import { MatMenu, MatMenuModule } from '@angular/material/menu';

import { SelectOption } from '../pill-select/pill-select.component';

/**
 * A form dropdown: a full-width field showing the chosen value; clicking it opens the choices, the chosen one
 * ticked. The field-shaped sibling of app-pill-select, with the same open list. Built on mat-menu, which gives
 * it keyboard use, focus handling and positioning.
 *
 * <label for="type">Check type</label>
 * <app-select inputId="type" [options]="options" [value]="type" (valueChange)="setType($event)" />
 *
 * The open list is drawn in an overlay at the end of <body>, outside this component, so styles here cannot
 * reach it: its look is the `.app-select-panel` block in styles/pill-select.scss.
 */
@Component({
  selector: 'app-select',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatMenuModule],
  template: `
    <button #trigger type="button" class="field" [id]="inputId()" [matMenuTriggerFor]="menu" [disabled]="disabled()"
            [class.empty]="!chosen()" [attr.aria-invalid]="invalid() || null" [attr.aria-label]="ariaLabel() || null"
            (menuOpened)="fitPanel()">
      <span class="label">{{ chosen()?.label ?? value() ?? placeholder() }}</span>
      <svg class="chev" width="16" height="16" viewBox="0 0 24 24" fill="none" aria-hidden="true"><path d="M6 9l6 6 6-6" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"/></svg>
    </button>
    <mat-menu #menu="matMenu" class="app-select-panel">
      @for (option of options(); track option.value) {
        <button mat-menu-item type="button" role="menuitemradio" [attr.aria-checked]="option.value === value()"
                [class.selected]="option.value === value()" (click)="choose(option.value)">
          <span class="tick" aria-hidden="true">
            @if (option.value === value()) {
              <svg width="12" height="12" viewBox="0 0 24 24" fill="none"><path d="M5 13l5 5L20 6" stroke="currentColor" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/></svg>
            }
          </span>
          <span class="option">
            <span class="option-label">{{ option.label }}</span>
            @if (option.description) {
              <small>{{ option.description }}</small>
            }
          </span>
        </button>
      }
    </mat-menu>
  `,
  styles: [`
    :host { display: block; min-width: 0; }
    .field {
      display: flex; align-items: center; justify-content: space-between; gap: 10px; box-sizing: border-box; width: 100%; min-height: 38px;
      padding: 8px 12px; border: 1px solid #c9cad6; border-radius: 8px; background: #fff; color: #0d0d12;
      font: 500 15px Figtree, -apple-system, "Segoe UI", sans-serif; text-align: left; cursor: pointer;
      &:hover:not(:disabled) { border-color: #2a2c3a; }
      &[aria-expanded="true"], &[aria-expanded="true"]:hover { border-color: #0b5394; box-shadow: 0 0 0 3px #e6eef7; }
      &[aria-expanded="true"] .chev { transform: rotate(180deg); }
      &[aria-invalid="true"] { border-color: #b8566a; }
      &:disabled { background: #f0f0f7; border-color: #e3e4ec; color: #6b6e85; cursor: not-allowed; }
      &:focus-visible { outline: 2px solid #5b8fc7; outline-offset: 2px; }
      &.empty .label { color: #6b6e85; font-weight: 400; }
    }
    .label { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .chev { flex: none; color: #6b6e85; transition: transform .15s; }
  `]
})
export class SelectComponent<T extends string = string> {
  readonly options = input.required<SelectOption<T>[]>();
  readonly value = input.required<T | null | undefined>();
  /** Id of the field, so a <label for> names it. */
  readonly inputId = input<string>();
  /** For screen readers, when no <label> names the field. */
  readonly ariaLabel = input<string>();
  readonly disabled = input(false);
  readonly invalid = input(false);
  /** Shown, greyed, when nothing is chosen. */
  readonly placeholder = input('Select…');
  readonly valueChange = output<T>();

  private readonly menu = viewChild.required<MatMenu>('menu');
  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');

  protected readonly chosen = computed(() => this.options().find(option => option.value === this.value()));

  protected choose(value: T): void {
    if (value !== this.value()) {
      this.valueChange.emit(value);
    }
  }

  /** The open list is at least as wide as the field, as in the mockup. */
  protected fitPanel(): void {
    const panel = document.getElementById(this.menu().panelId);
    if (panel) {
      panel.style.minWidth = `${this.trigger().nativeElement.offsetWidth}px`;
    }
  }
}
