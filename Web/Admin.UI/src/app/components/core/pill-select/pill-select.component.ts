import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { MatMenuModule } from '@angular/material/menu';

/** One choice of the select, with an optional line under it. */
export interface SelectOption<T extends string = string> {
  value: T;
  label: string;
  description?: string;
}

/**
 * A single choice shown as a pill; clicking it opens the choices, each with an optional description,
 * the chosen one ticked. Built on mat-menu, which gives it keyboard use, focus handling and positioning.
 *
 * <app-pill-select [options]="options" [value]="type" ariaLabel="Scored by" (valueChange)="setType($event)" />
 *
 * The open list is drawn in an overlay at the end of <body>, outside this component, so styles here cannot
 * reach it: its look is the `.app-pill-select-panel` block in styles/pill-select.scss.
 */
@Component({
  selector: 'app-pill-select',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatMenuModule],
  template: `
    <button type="button" class="pill" [matMenuTriggerFor]="menu" [disabled]="disabled()" [attr.aria-label]="ariaLabel() + ': ' + selectedLabel()">
      <span class="pill-label">{{ selectedLabel() }}</span>
      @if (!disabled()) {
        <svg class="chev" width="14" height="14" viewBox="0 0 24 24" fill="none" aria-hidden="true"><path d="M6 9l6 6 6-6" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"/></svg>
      }
    </button>
    <mat-menu #menu="matMenu" class="app-pill-select-panel">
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
    :host { display: inline-flex; vertical-align: middle; }
    .pill {
      display: inline-flex; align-items: center; gap: 4px; padding: 5px 12px; border: 1.5px solid #0b5394; border-radius: 999px;
      background: #fff; color: #064173; font: 700 15px Figtree, -apple-system, "Segoe UI", sans-serif; cursor: pointer;
      &:hover:not(:disabled) { background: #e6eef7; }
      &:focus-visible { outline: 2px solid #5b8fc7; outline-offset: 2px; }
      &[aria-expanded="true"] { box-shadow: 0 0 0 3px #e6eef7; }
      &:disabled { background: #f0f0f7; border-color: #e3e4ec; color: #2a2c3a; cursor: default; }
    }
    .chev { color: #0b5394; flex: none; }
  `]
})
export class PillSelectComponent<T extends string = string> {
  readonly options = input.required<SelectOption<T>[]>();
  readonly value = input.required<T | null | undefined>();
  /** What is being chosen, for screen readers: "Scored by". */
  readonly ariaLabel = input.required<string>();
  readonly disabled = input(false);
  /** Shown when the value is not one of the options. */
  readonly placeholder = input('Select…');
  readonly valueChange = output<T>();

  protected readonly selectedLabel = computed(() =>
    this.options().find(option => option.value === this.value())?.label ?? this.value() ?? this.placeholder());

  protected choose(value: T): void {
    if (value !== this.value()) {
      this.valueChange.emit(value);
    }
  }
}
