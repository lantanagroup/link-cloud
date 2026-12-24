import { RubricVersionStatus } from '../../../interfaces/validation/rubric.interface';
import { MenuItem, MenuSection } from '../../core/actions-menu/actions-menu.component';
import { RUBRIC_MENU_LABELS } from './rubric-v2-text.constants';

/** Everything the editor's "More" menu can offer. The list row builds its own menu (RowAction). */
export type RubricMenuAction =
  | 'history' | 'compare'
  | 'import' | 'export-yaml' | 'export-json' | 'copy'
  | 'retire' | 'delete';

/** An entry of a rubric "More" menu: the core menu item, with the rubric actions. */
export type RubricMenuItem = MenuItem<RubricMenuAction>;

/** A group of items; the menu draws a divider between groups. */
export type RubricMenuSection = MenuSection<RubricMenuAction>;

/** What the menus need to know about the version they act on. */
export interface RubricMenuContext {
  status: RubricVersionStatus;
  /** How many versions the rubric has, this one included. */
  versionCount: number;
  /** An unsaved new rubric: it has no history and cannot be retired or deleted yet. */
  isNew?: boolean;
}

const item = (action: RubricMenuAction, danger = false): RubricMenuItem =>
  danger ? { action, label: RUBRIC_MENU_LABELS[action], danger } : { action, label: RUBRIC_MENU_LABELS[action] };

/** Only the items whose condition holds. */
const when = (condition: boolean, ...items: RubricMenuItem[]): RubricMenuItem[] => (condition ? items : []);

/**
 * The editor header's "More" menu, in three groups as in the V2 mockup: looking back, files, and the
 * actions that end a version. A group left with no items is dropped, so no divider is drawn for it.
 */
export function editorMenuSections({ status, versionCount, isNew = false }: RubricMenuContext): RubricMenuSection[] {
  const history = when(!isNew, item('history'), ...when(versionCount > 1, item('compare')));
  const files = [...when(status === 'DRAFT', item('import')), item('export-yaml'), item('export-json'), item('copy')];
  const end = when(!isNew,
    // a draft can only be deleted, a published version only retired; a retired version neither
    ...when(status === 'PUBLISHED', item('retire', true)),
    ...when(status === 'DRAFT', item('delete', true)));
  return [history, files, end].filter(section => section.length > 0);
}
