import { Router } from '@angular/router';

import { IRubricDefinition } from '../../../interfaces/validation/rubric.interface';

// What is handed to the draft editor through the browser's history when a page sends someone there. It is
// in a file of its own so a page can name it without loading the editor.

/** A definition for the editor to open, unsaved, in place of a blank one or a copy. */
export const EDITOR_DEFINITION_STATE = 'rubricEditorDefinition';

/** A message for the editor to show once it has opened. */
export const EDITOR_NOTICE_STATE = 'rubricEditorNotice';

/** What the service found wrong with a handed definition ($validate's errors), shown on its fields once it opens. */
export const EDITOR_ERRORS_STATE = 'rubricEditorErrors';

/** The rubric a new draft was copied from, so the editor can offer to copy another one instead. */
export const EDITOR_COPY_FROM_STATE = 'rubricEditorCopyFrom';

function take<T>(key: string, accept: (value: unknown) => value is T): T | null {
  const state = window.history.state as Record<string, unknown> | null;
  const value = state?.[key];
  if (!accept(value)) {
    return null;
  }
  // Removed once read, so reloading the page does not act on it a second time.
  window.history.replaceState({ ...state, [key]: undefined }, '');
  return value;
}

/** The message handed to the editor, read once. */
export function takeEditorNotice(): string | null {
  return take(EDITOR_NOTICE_STATE, (value): value is string => typeof value === 'string');
}

/** The rubric the handed definition was copied from, read once. */
export function takeEditorCopyFrom(): string | null {
  return take(EDITOR_COPY_FROM_STATE, (value): value is string => typeof value === 'string');
}

/** The service's errors about the handed definition, read once; none when there were none. */
export function takeEditorErrors(): string[] {
  return take(EDITOR_ERRORS_STATE, (value): value is string[] => Array.isArray(value) && value.every(item => typeof item === 'string')) ?? [];
}

/** The definition handed to the editor, read once. */
export function takeEditorDefinition(): IRubricDefinition | null {
  return take(EDITOR_DEFINITION_STATE,
    (value): value is IRubricDefinition => !!value && typeof value === 'object' && 'id' in value && 'semver' in value);
}

/** Opens the V2 rubric editor on a definition, unsaved, with a message shown once it opens; `copyFrom` names the rubric it copies. */
export function openInEditor(router: Router, definition: IRubricDefinition, notice: string, copyFrom?: string): Promise<boolean> {
  return router.navigate(['/rubrics-v2', '-', 'new'], {
    state: { [EDITOR_DEFINITION_STATE]: definition, [EDITOR_NOTICE_STATE]: notice, [EDITOR_COPY_FROM_STATE]: copyFrom }
  });
}
