import { booleanAttribute, ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { MatDividerModule } from '@angular/material/divider';
import { MatMenuModule } from '@angular/material/menu';

import { TooltipDirective } from '../tooltip/tooltip.directive';

/** One entry of the menu. `T` is the feature's own set of action names. */
export interface MenuItem<T extends string = string> {
  action: T;
  label: string;
  /** Shown in red: the action removes or locks something. */
  danger?: boolean;
  /** Shown in the brand colour: the main thing to do from here. */
  primary?: boolean;
  /** Listed, but cannot be chosen (for example while it is already running). */
  disabled?: boolean;
  /** A small picture before the label, from the menu's own set. */
  icon?: MenuIcon;
}

/** The pictures a menu item may show. Add one here when a menu needs it, so every menu draws it the same. */
export type MenuIcon = 'add' | 'copy' | 'history' | 'compare' | 'edit' | 'download' | 'retire' | 'delete';

/** A group of items; the menu draws a divider between groups. */
export type MenuSection<T extends string = string> = MenuItem<T>[];

/**
 * A "⋯" More actions button with a menu. The caller decides what is in it and handles the action it emits;
 * this component only draws the groups, with a divider between them, and skips empty groups.
 * mat-menu gives it keyboard use, focus handling, positioning and closing on an outside click.
 *
 * It knows nothing about any feature: a feature builds its sections (labels included) and passes them in,
 * e.g. <app-actions-menu [sections]="sections" (action)="onAction($event)" />.
 *
 * The open menu is drawn in an overlay at the end of <body>, outside this component, so styles here cannot
 * reach it: the panel's look is the `.app-actions-menu-panel` block in styles/actions-menu.scss.
 */
@Component({
  selector: 'app-actions-menu',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatMenuModule, MatDividerModule, TooltipDirective],
  template: `
    <button type="button" class="more-btn" [class.compact]="compact()" [matMenuTriggerFor]="menu"
            [attr.aria-label]="label()" [appTooltip]="label()" [disabled]="!groups().length">
      <svg width="18" height="18" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
        <circle cx="5" cy="12" r="1.8"/><circle cx="12" cy="12" r="1.8"/><circle cx="19" cy="12" r="1.8"/>
      </svg>
    </button>
    <mat-menu #menu="matMenu" xPosition="before" class="app-actions-menu-panel">
      @for (group of groups(); track $index; let last = $last) {
        @for (item of group; track item.action) {
          <button mat-menu-item type="button" [class.danger]="item.danger" [class.primary]="item.primary" [disabled]="item.disabled"
                  (click)="action.emit(item.action)">
            <!-- matMenuItemIcon puts the icon beside the label, in the item's row, not inside the label's box -->
            @if (item.icon) {
              <svg matMenuItemIcon class="menu-icon" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8"
                   stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                @switch (item.icon) {
                  @case ('add') { <rect x="4" y="4" width="16" height="16" rx="3"/><path d="M12 8.5v7M8.5 12h7"/> }
                  @case ('copy') { <rect x="9" y="9" width="12" height="12" rx="2"/><path d="M5 15H4a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h10a1 1 0 0 1 1 1v1"/> }
                  @case ('history') { <path d="M3.5 12a8.5 8.5 0 1 0 2.5-6"/><path d="M3 4v4h4"/><path d="M12 7.5V12l3 2"/> }
                  @case ('compare') { <path d="M8 4v16M16 4v16"/><path d="M4 8l4-4 4 4M12 16l4 4 4-4"/> }
                  @case ('edit') { <path d="M4 20h4L19 9l-4-4L4 16v4Z"/> }
                  @case ('download') { <path d="M12 4v11M7 10l5 5 5-5M5 20h14"/> }
                  @case ('retire') { <rect x="3" y="4" width="18" height="5" rx="1"/><path d="M5 9v10h14V9M10 13h4"/> }
                  @case ('delete') { <path d="M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13"/> }
                }
              </svg>
            }
            {{ item.label }}
          </button>
        }
        @if (!last) {
          <mat-divider />
        }
      }
    </mat-menu>
  `,
  styles: [`
    :host { display: inline-flex; }
    .more-btn {
      width: 38px; height: 38px; border-radius: 9px; display: inline-flex; align-items: center; justify-content: center;
      border: 1px solid #c9cad6; background: #fff; color: #0d0d12; cursor: pointer; padding: 0;
      &:hover:not(:disabled) { background: #eef3f9; }
      &:focus-visible { outline: 2px solid #5b8fc7; outline-offset: 2px; }
      &:disabled { background: #f0f0f7; border-color: #e3e4ec; color: #6b6e85; cursor: not-allowed; }
      &[aria-expanded="true"] { border-color: #0b5394; background: #eef3f9; color: #0b5394; }
    }
    /* in a table row: a little smaller and lighter, so a column of them stays quiet */
    .compact {
      width: 36px; height: 36px; border-color: #e3e4ec; color: #2a2c3a;
      &:hover:not(:disabled) { border-color: #0b5394; color: #0b5394; }
    }
  `]
})
export class ActionsMenuComponent<T extends string = string> {
  readonly sections = input.required<MenuSection<T>[]>();
  /** The button's accessible name and tooltip. */
  readonly label = input<string>('More actions');
  /** The smaller button, for a menu in each row of a table. */
  readonly compact = input(false, { transform: booleanAttribute });
  readonly action = output<T>();

  protected readonly groups = computed(() => this.sections().filter(section => section.length > 0));
}
