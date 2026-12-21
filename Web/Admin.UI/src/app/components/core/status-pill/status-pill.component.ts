import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** The colour of a pill, by meaning rather than by hue. */
export type StatusPillTone = 'success' | 'warning' | 'danger' | 'info' | 'neutral';

/**
 * A short status as a coloured pill with a dot, e.g. "Draft", "Published", "Retired · was published".
 * It knows nothing about any feature: the caller turns its own status into a tone and the words.
 *
 * <app-status-pill tone="success" label="Published" />
 * <app-status-pill tone="neutral" label="Retired" detail="was published" />
 */
@Component({
  selector: 'app-status-pill',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '[class]': '"tone-" + tone()' },
  template: `{{ label() }}@if (detail()) {<span class="detail">{{ ' · ' + detail() }}</span>}`,
  styles: [`
    :host {
      display: inline-flex; align-items: center; gap: 5px; font-size: 13.5px; font-weight: 500;
      padding: 3px 9px; border-radius: 6px; white-space: nowrap;
      &::before { content: ""; width: 6px; height: 6px; border-radius: 50%; background: currentColor; flex: none; }
    }
    .detail { font-weight: 400; opacity: .85; white-space: pre; }
    :host(.tone-success) { background: #eef5e4; color: #3f7a12; }
    :host(.tone-warning) { background: #fff1ea; color: #b4521c; }
    :host(.tone-danger) { background: #fbf1f3; color: #b8566a; }
    :host(.tone-info) { background: #e6eef7; color: #064173; }
    :host(.tone-neutral) { background: #ececf4; color: #6b6e85; }
  `]
})
export class StatusPillComponent {
  readonly tone = input<StatusPillTone>('neutral');
  readonly label = input.required<string>();
  /** Lighter text after the label, e.g. "was published". */
  readonly detail = input<string | undefined>();
}
