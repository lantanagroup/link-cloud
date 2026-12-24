import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';

import { RubricVersionStatus } from '../../../../interfaces/validation/rubric.interface';
import { ActionsMenuComponent } from '../../../core/actions-menu/actions-menu.component';
import { FullTextTitleDirective } from '../../../core/full-text-title/full-text-title.directive';
import { RubricMenuAction, RubricMenuSection } from '../../rubric-v2-shared/rubric-v2-actions';
import { StatusBadgeComponent } from '../../rubric-v2-shared/status-badge/status-badge.component';
import { RUBRIC_V2_TEXT } from '../../rubric-v2-shared/rubric-v2-text.constants';

/**
 * The top of the editor (mockup v8: light, no coloured band): back link, title, status, the More menu, and
 * the main buttons. A draft's title is edited in place. A draft gets Save draft and Publish version; a published or retired version gets
 * + New version. Presentational only: it shows what it is given and emits what was clicked.
 */
@Component({
  selector: 'rb-editor-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, ActionsMenuComponent, FullTextTitleDirective, StatusBadgeComponent],
  templateUrl: './editor-header.component.html',
  styleUrl: './editor-header.component.scss'
})
export class EditorHeaderComponent {
  readonly heading = input.required<string>();
  /** True when the heading is the rubric id standing in for a missing title. */
  readonly headingIsId = input(false);
  readonly status = input.required<RubricVersionStatus>();
  readonly publishedAt = input<string | undefined>();
  readonly menuSections = input.required<RubricMenuSection[]>();
  /** Unsaved edits: Save draft becomes the main button. */
  readonly dirty = input(false);
  /** A save or lifecycle call is running: the buttons wait. */
  readonly busy = input(false);
  /** Every item of the publishing checklist is done. */
  readonly canPublish = input(false);
  /** A draft: the heading is an input that renames the rubric. */
  readonly editable = input(false);
  /** The draft's title, as typed; may be empty. */
  readonly title = input('');
  /** Shown in the empty title input, as the heading falls back to it. */
  readonly rubricId = input('');

  protected readonly text = RUBRIC_V2_TEXT.header;
  /** The service's limit for a title. */
  protected readonly maxTitle = 256;

  readonly action = output<RubricMenuAction>();
  readonly saveDraft = output<void>();
  readonly publish = output<void>();
  readonly newVersion = output<void>();
  readonly titleChange = output<string>();
}
