import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { MatDividerModule } from '@angular/material/divider';
import { MatMenuModule } from '@angular/material/menu';

/** One entry of the menu. `T` is the feature's own set of action names. */
export interface MenuItem<T extends string = string> {
  action: T;
  label: string;
  /** Shown in red: the action removes or locks something. */
  danger?: boolean;
}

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
  imports: [MatMenuModule, MatDividerModule],
  template: `
    <button type="button" class="more-btn" [matMenuTriggerFor]="menu"
            [attr.aria-label]="label()" [title]="label()" [disabled]="!groups().length">
      <svg width="18" height="18" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
        <circle cx="5" cy="12" r="1.8"/><circle cx="12" cy="12" r="1.8"/><circle cx="19" cy="12" r="1.8"/>
      </svg>
    </button>
    <mat-menu #menu="matMenu" xPosition="before" class="app-actions-menu-panel">
      @for (group of groups(); track $index; let last = $last) {
        @for (item of group; track item.action) {
          <button mat-menu-item type="button" [class.danger]="item.danger" (click)="action.emit(item.action)">{{ item.label }}</button>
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
    }
  `]
})
export class ActionsMenuComponent<T extends string = string> {
  readonly sections = input.required<MenuSection<T>[]>();
  /** The button's accessible name and tooltip. */
  readonly label = input<string>('More actions');
  readonly action = output<T>();

  protected readonly groups = computed(() => this.sections().filter(section => section.length > 0));
}
