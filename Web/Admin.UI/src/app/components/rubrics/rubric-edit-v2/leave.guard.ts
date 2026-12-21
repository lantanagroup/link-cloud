import { CanDeactivateFn } from '@angular/router';

/** A page that may hold unsaved work, and decides (asking the user if need be) whether it can be left. */
export interface LeaveConfirmable {
  canLeave(): boolean | Promise<boolean>;
}

/**
 * Asks the V2 editor before leaving it, by link, Back or a change of version in the address. In a file of its
 * own, so the routes can name it without loading the editor with them.
 */
export const confirmLeavingRubricEditV2: CanDeactivateFn<LeaveConfirmable> = page => page.canLeave();
