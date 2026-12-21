import { CdkConnectedOverlay, CdkOverlayOrigin, ConnectedPosition } from '@angular/cdk/overlay';
import { ChangeDetectionStrategy, Component, computed, ElementRef, input, output, signal, viewChild } from '@angular/core';

/**
 * A button that opens a searchable checklist. Each tick applies at once (`selectedChange`), kept in the
 * order of `options`; Done or a click outside closes it. For long lists such as FHIR resource types.
 *
 * <app-multi-select [options]="types" [selected]="chosen" label="+ add FHIR resource"
 *                   searchPlaceholder="Search FHIR resources" (selectedChange)="chosen = $event" />
 *
 * The checklist is drawn in a CDK overlay, but from this component's own template, so the styles below
 * still apply to it.
 */
@Component({
  selector: 'app-multi-select',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkOverlayOrigin, CdkConnectedOverlay],
  template: `
    <button type="button" class="trigger" cdkOverlayOrigin #origin="cdkOverlayOrigin" [disabled]="disabled()"
            aria-haspopup="dialog" [attr.aria-expanded]="open()" (click)="open() ? close() : openList()">{{ label() }}</button>
    <ng-template cdkConnectedOverlay [cdkConnectedOverlayOrigin]="origin" [cdkConnectedOverlayOpen]="open()"
                 [cdkConnectedOverlayPositions]="positions" cdkConnectedOverlayHasBackdrop
                 cdkConnectedOverlayBackdropClass="cdk-overlay-transparent-backdrop"
                 (backdropClick)="close()" (detach)="close()" (overlayKeydown)="onKeydown($event)" (attach)="focusSearch()">
      <div class="pop" role="dialog" [attr.aria-label]="dialogLabel() || label()">
        <div class="search">
          <input #search type="text" [placeholder]="searchPlaceholder()" [attr.aria-label]="searchPlaceholder()" autocomplete="off"
                 [value]="query()" (input)="query.set($any($event.target).value)">
        </div>
        <div class="list">
          @for (option of filtered(); track option) {
            <label class="row">
              <input type="checkbox" [checked]="chosen().has(option)" (change)="toggle(option, $any($event.target).checked)">
              <span>{{ option }}</span>
            </label>
          } @empty {
            <div class="none">{{ noMatches() }}</div>
          }
        </div>
        <div class="foot">
          <span class="count">{{ selected().length }} {{ selectedText() }}</span>
          <span class="acts">
            <button type="button" class="link" [disabled]="!selected().length" (click)="selectedChange.emit([])">{{ clearText() }}</button>
            <button type="button" class="done" (click)="close()">{{ doneText() }}</button>
          </span>
        </div>
      </div>
    </ng-template>
  `,
  styles: [`
    :host { display: inline-block; vertical-align: middle; }
    .trigger {
      display: inline-flex; align-items: center; padding: 3px 11px; border: 1px dashed #c9cad6; border-radius: 999px; background: none;
      color: #6b6e85; font: 14px Figtree, -apple-system, "Segoe UI", sans-serif; cursor: pointer;
      &:hover:not(:disabled) { color: #0b5394; border-color: #0b5394; }
      &:focus-visible { outline: 2px solid #5b8fc7; outline-offset: 2px; }
      &:disabled { cursor: default; opacity: .6; }
    }
    .pop {
      width: 300px; padding: 6px; background: #fff; border: 1px solid #e3e4ec; border-radius: 12px; font-family: Figtree, -apple-system, "Segoe UI", sans-serif; color: #0d0d12;
      box-shadow: 0 1px 2px rgba(40, 42, 60, .05), 0 6px 18px rgba(40, 42, 60, .08);
    }
    .search { padding: 4px 4px 6px; }
    .search input { width: 100%; box-sizing: border-box; height: 36px; padding: 0 10px; border: 1px solid #c9cad6; border-radius: 8px; font: inherit; font-size: 15px; }
    .search input:focus { outline: none; border-color: #0b5394; box-shadow: 0 0 0 3px #e6eef7; }
    .list { max-height: 260px; overflow-y: auto; }
    .row { display: flex; align-items: center; gap: 10px; padding: 6px 10px; border-radius: 8px; font-size: 15px; cursor: pointer; }
    .row:hover { background: #f0f0f7; }
    .row input { width: 16px; height: 16px; margin: 0; accent-color: #0b5394; }
    .none { padding: 12px 10px; color: #2a2c3a; font-size: 15px; }
    .foot { display: flex; align-items: center; justify-content: space-between; gap: 10px; border-top: 1px solid #e3e4ec; margin: 6px -6px -6px; padding: 8px 10px; font-size: 14px; color: #2a2c3a; }
    .acts { display: flex; align-items: center; gap: 14px; }
    .link { border: 0; background: none; padding: 0; color: #0b5394; font: 600 14px Figtree, -apple-system, "Segoe UI", sans-serif; cursor: pointer; }
    .link:disabled { opacity: .4; cursor: default; }
    .link:hover:not(:disabled) { text-decoration: underline; }
    .done { height: 32px; padding: 0 14px; border: 1px solid #064173; border-radius: 8px; background: #064173; color: #fff; font: 600 14px Figtree, -apple-system, "Segoe UI", sans-serif; cursor: pointer; }
    .done:hover { background: #0b5394; }
    button:focus-visible { outline: 2px solid #5b8fc7; outline-offset: 2px; }
  `]
})
export class MultiSelectComponent {
  readonly options = input.required<string[]>();
  readonly selected = input.required<string[]>();
  /** The button's text, such as "+ add FHIR resource". */
  readonly label = input.required<string>();
  /** The checklist's accessible name; the button's text when absent. */
  readonly dialogLabel = input<string>();
  readonly searchPlaceholder = input('Search');
  readonly noMatches = input('No matches');
  readonly clearText = input('Clear all');
  readonly doneText = input('Done');
  readonly selectedText = input('selected');
  readonly disabled = input(false);
  readonly selectedChange = output<string[]>();

  protected readonly open = signal(false);
  protected readonly query = signal('');
  protected readonly chosen = computed(() => new Set(this.selected()));
  protected readonly filtered = computed(() => {
    const query = this.query().trim().toLowerCase();
    return query ? this.options().filter(option => option.toLowerCase().includes(query)) : this.options();
  });
  protected readonly positions: ConnectedPosition[] = [
    { originX: 'start', originY: 'bottom', overlayX: 'start', overlayY: 'top', offsetY: 6 },
    { originX: 'start', originY: 'top', overlayX: 'start', overlayY: 'bottom', offsetY: -6 }
  ];

  private readonly origin = viewChild.required(CdkOverlayOrigin);
  private readonly search = viewChild<ElementRef<HTMLInputElement>>('search');

  protected openList(): void {
    this.query.set('');
    this.open.set(true);
  }

  protected close(): void {
    if (!this.open()) {
      return;
    }
    this.open.set(false);
    (this.origin().elementRef.nativeElement as HTMLElement).focus();
  }

  protected focusSearch(): void {
    setTimeout(() => this.search()?.nativeElement.focus());
  }

  protected toggle(option: string, on: boolean): void {
    const order = this.options();
    this.selectedChange.emit(order.filter(item => item === option ? on : this.chosen().has(item)));
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      this.close();
    }
  }
}
