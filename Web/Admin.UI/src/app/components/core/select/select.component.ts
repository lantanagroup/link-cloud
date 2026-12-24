import { CdkListbox, CdkOption, ListboxValueChangeEvent } from '@angular/cdk/listbox';
import { CdkConnectedOverlay, CdkOverlayOrigin, ConnectedPosition } from '@angular/cdk/overlay';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  input,
  model,
  signal,
  viewChild
} from '@angular/core';

/** One choice of the select, with an optional line under it. */
export interface SelectOption<T extends string = string> {
  value: T;
  label: string;
  description?: string;
}

/** `field`: a full-width form field. `pill`: a rounded pill inside a sentence ("Scored by [Pass / fail]"). */
export type SelectAppearance = 'field' | 'pill';

/**
 * Choose one value from a list. The app's only single-choice dropdown: forms, filters and in-sentence pills all
 * use it, so they look and behave the same.
 *
 * Built on the Angular CDK: the list is a CDK listbox (role="listbox", arrow keys, Home/End, type-ahead, the
 * chosen option announced as selected) drawn in a CDK overlay, so a dialog or a scrolling box cannot clip it.
 * The overlay is drawn from this component's own template, so the styles below reach it.
 *
 * <label for="type">Check type</label>
 * <app-select inputId="type" [options]="options" [value]="type" (valueChange)="setType($event)" />
 * <app-select ariaLabel="Version" [options]="versions" [(value)]="semver" />
 * <app-select appearance="pill" ariaLabel="Scored by" [options]="policies" [value]="policy" (valueChange)="set($event)" />
 */
@Component({
  selector: 'app-select',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CdkOverlayOrigin, CdkConnectedOverlay, CdkListbox, CdkOption],
  host: { '[class.pill-host]': 'appearance() === "pill"' },
  template: `
    <button #trigger type="button" [class]="appearance()" cdkOverlayOrigin #origin="cdkOverlayOrigin"
            [id]="inputId()" [disabled]="disabled()" [class.empty]="!chosen()"
            aria-haspopup="listbox" [attr.aria-expanded]="open()" [attr.aria-invalid]="invalid() || null"
            [attr.aria-label]="ariaLabel() ? ariaLabel() + ': ' + shown() : null"
            (click)="toggle()" (keydown.arrowDown)="$event.preventDefault(); openList()">
      <span class="label">{{ shown() }}</span>
      @if (!(appearance() === 'pill' && disabled())) {
        <svg class="chev" width="16" height="16" viewBox="0 0 24 24" fill="none" aria-hidden="true"><path d="M6 9l6 6 6-6" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"/></svg>
      }
    </button>
    <ng-template cdkConnectedOverlay [cdkConnectedOverlayOrigin]="origin" [cdkConnectedOverlayOpen]="open()"
                 [cdkConnectedOverlayPositions]="positions()" [cdkConnectedOverlayMinWidth]="width()"
                 (overlayOutsideClick)="closeFromOutside($event)" (detach)="open.set(false)" (attach)="focusList()"
                 (overlayKeydown)="onKeydown($event)">
      <ul #list cdkListbox class="list" [attr.aria-label]="ariaLabel() || null" [attr.aria-labelledby]="ariaLabel() ? null : inputId()"
          [cdkListboxValue]="selection()" (cdkListboxValueChange)="choose($event)"
          (keyup.enter)="close()" (keyup.space)="close()">
        @for (option of options(); track option.value) {
          <li [cdkOption]="option.value" class="option" [class.selected]="option.value === value()" (click)="close()">
            <span class="tick" aria-hidden="true">
              @if (option.value === value()) {
                <svg width="12" height="12" viewBox="0 0 24 24" fill="none"><path d="M5 13l5 5L20 6" stroke="currentColor" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/></svg>
              }
            </span>
            <span class="text">
              <span class="option-label">{{ option.label }}</span>
              @if (option.description) {
                <small>{{ option.description }}</small>
              }
            </span>
          </li>
        }
      </ul>
    </ng-template>
  `,
  styles: [`
    :host { display: block; min-width: 0; }
    :host(.pill-host) { display: inline-flex; vertical-align: middle; }
    button { font-family: Figtree, -apple-system, "Segoe UI", sans-serif; cursor: pointer; text-align: left; }
    button:focus-visible { outline: 2px solid #5b8fc7; outline-offset: 2px; }
    .label { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .chev { flex: none; color: #6b6e85; transition: transform .15s; }
    [aria-expanded="true"] .chev { transform: rotate(180deg); }

    .field {
      display: flex; align-items: center; justify-content: space-between; gap: 10px; box-sizing: border-box; width: 100%; min-height: 38px;
      padding: 8px 12px; border: 1px solid #c9cad6; border-radius: 8px; background: #fff; color: #0d0d12; font-size: 15px; font-weight: 500;
      &:hover:not(:disabled) { border-color: #2a2c3a; }
      &[aria-expanded="true"], &[aria-expanded="true"]:hover { border-color: #0b5394; box-shadow: 0 0 0 3px #e6eef7; }
      &[aria-invalid="true"] { border-color: #b8566a; }
      &:disabled { background: #f0f0f7; border-color: #e3e4ec; color: #6b6e85; cursor: not-allowed; }
      &.empty .label { color: #6b6e85; font-weight: 400; }
    }

    .pill {
      display: inline-flex; align-items: center; gap: 4px; padding: 5px 12px; border: 1.5px solid #0b5394; border-radius: 999px;
      background: #fff; color: #064173; font-size: 15px; font-weight: 700;
      .chev { color: #0b5394; width: 14px; height: 14px; }
      &:hover:not(:disabled) { background: #e6eef7; }
      &[aria-expanded="true"] { box-shadow: 0 0 0 3px #e6eef7; }
      &:disabled { background: #f0f0f7; border-color: #e3e4ec; color: #2a2c3a; cursor: default; }
    }

    /* the open list: drawn over the page, outside the host, so it sets its own font */
    .list {
      width: max-content; min-width: 100%; max-width: min(440px, 88vw); max-height: 300px; box-sizing: border-box; overflow-y: auto;
      margin: 0; padding: 6px; list-style: none; background: #fff; border: 1px solid #e3e4ec; border-radius: 12px;
      box-shadow: 0 1px 2px rgba(40, 42, 60, .05), 0 6px 18px rgba(40, 42, 60, .05);
      font-family: Figtree, -apple-system, "Segoe UI", sans-serif; outline: none;
    }
    .option {
      display: flex; align-items: flex-start; gap: 9px; padding: 8px 10px; border-radius: 8px; color: #0d0d12;
      font-size: 15px; font-weight: 500; line-height: 1.35; cursor: pointer; outline: none;
      &:hover, &.cdk-option-active, &:focus-visible { background: #f0f0f7; }
      &.selected { background: #e6eef7; color: #064173; font-weight: 700; }
    }
    .tick { width: 14px; flex: none; margin-top: 3px; color: #0b5394; }
    .text { display: block; min-width: 0; }
    .text small { display: block; margin-top: 1px; font-size: 12.5px; font-weight: 400; color: #6b6e85; }

    @media (prefers-reduced-motion: reduce) { .chev { transition: none; } }
  `]
})
export class SelectComponent<T extends string = string> {
  readonly options = input.required<SelectOption<T>[]>();
  /** The chosen value. Bind one way with (valueChange), or two way with [(value)]. */
  readonly value = model<T | null | undefined>();
  readonly appearance = input<SelectAppearance>('field');
  /** Id of the field, so a <label for> names it. */
  readonly inputId = input<string>();
  /** What is being chosen, for screen readers, when no <label> names it: read as "Version: 1.0.0". */
  readonly ariaLabel = input<string>();
  readonly disabled = input(false);
  readonly invalid = input(false);
  /** Shown, greyed, when nothing is chosen. */
  readonly placeholder = input('Select…');
  /** Lines the list up with the field's right edge, for a select near the right of the screen. */
  readonly alignRight = input(false);

  protected readonly open = signal(false);
  /** The list is at least as wide as the field. */
  protected readonly width = signal(0);
  protected readonly chosen = computed(() => this.options().find(option => option.value === this.value()));
  /** A value that is not one of the choices is still shown, so nothing is hidden. */
  protected readonly shown = computed(() => this.chosen()?.label ?? this.value() ?? this.placeholder());
  /** An empty string is a real choice too, such as "All versions". */
  protected readonly selection = computed(() => this.value() === null || this.value() === undefined ? [] : [this.value() as T]);
  protected readonly positions = computed<ConnectedPosition[]>(() => {
    const x = this.alignRight() ? 'end' : 'start';
    return [
      { originX: x, originY: 'bottom', overlayX: x, overlayY: 'top', offsetY: 6 },
      { originX: x, originY: 'top', overlayX: x, overlayY: 'bottom', offsetY: -6 }
    ];
  });

  private readonly trigger = viewChild.required<ElementRef<HTMLButtonElement>>('trigger');
  private readonly list = viewChild<ElementRef<HTMLElement>>('list');
  private readonly injector = inject(Injector);

  protected toggle(): void {
    if (this.open()) {
      this.close();
    } else {
      this.openList();
    }
  }

  protected openList(): void {
    if (this.disabled() || this.open()) {
      return;
    }
    this.width.set(this.trigger().nativeElement.offsetWidth);
    this.open.set(true);
  }

  /** The listbox puts focus on the chosen option, or the first, once it is drawn. */
  protected focusList(): void {
    afterNextRender(() => this.list()?.nativeElement.focus(), { injector: this.injector });
  }

  /**
   * Clicking or pressing Enter on an option chooses it. The listbox reports nothing when the current option is
   * chosen again, so the option's click and the list's Enter/Space key-up also close it (see the template).
   */
  protected choose(event: ListboxValueChangeEvent<T>): void {
    const picked = event.option?.value;
    if (picked !== undefined && picked !== this.value()) {
      this.value.set(picked);
    }
    this.close();
  }

  /** A click on the field itself toggles it, so only clicks elsewhere close it here. */
  protected closeFromOutside(event: MouseEvent): void {
    if (!this.trigger().nativeElement.contains(event.target as Node)) {
      this.open.set(false);
    }
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      // kept from a dialog underneath, which would close too
      event.preventDefault();
      event.stopPropagation();
      this.close();
    } else if (event.key === 'Tab') {
      this.open.set(false);
    }
  }

  protected close(): void {
    if (!this.open()) {
      return;
    }
    this.open.set(false);
    this.trigger().nativeElement.focus();
  }
}
