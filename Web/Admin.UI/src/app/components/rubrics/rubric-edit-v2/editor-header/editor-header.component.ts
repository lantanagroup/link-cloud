import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';

import { RubricVersionStatus } from '../../../../interfaces/validation/rubric.interface';
import { ActionsMenuComponent } from '../../../core/actions-menu/actions-menu.component';
import { RubricMenuAction, RubricMenuSection } from '../../rubric-v2-shared/rubric-v2-actions';
import { StatusBadgeComponent } from '../../rubric-v2-shared/status-badge/status-badge.component';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

/**
 * The top of the editor (mockup v8: light, no coloured band): back link, the rubric id, status, the More menu,
 * and the main buttons. A draft gets Save draft and Publish version; a published or retired version gets
 * + New version. Presentational only: it shows what it is given and emits what was clicked.
 */
@Component({
  selector: 'rb-editor-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, ActionsMenuComponent, StatusBadgeComponent],
  templateUrl: './editor-header.component.html',
  styleUrl: './editor-header.component.scss'
})
export class EditorHeaderComponent {
  /** The rubric id; empty while a new rubric has none typed yet. */
  readonly heading = input.required<string>();
  readonly status = input.required<RubricVersionStatus>();
  readonly menuSections = input.required<RubricMenuSection[]>();
  /** Unsaved edits: Save draft becomes the main button. */
  readonly dirty = input(false);
  /** A save or lifecycle call is running: the buttons wait. */
  readonly busy = input(false);
  /** Every item of the publishing checklist is done. */
  readonly canPublish = input(false);
  protected readonly text = RUBRIC_V2_TEXT.header;

  readonly action = output<RubricMenuAction>();
  readonly saveDraft = output<void>();
  readonly publish = output<void>();
  readonly newVersion = output<void>();
}
