import {HISTORY_ACTION, NAVIGATION_SOURCE, type HistoryAction, type NavigationSource} from './constants';
import type {HistoryAdapter} from './history';

export interface HistoryDecision {
  source: NavigationSource;
  owned: boolean;
  redirected: boolean;
  replace: boolean;
  changed: boolean;
}

/** User clicks push; redirects and the first resolution replace; Back/Forward write nothing of their own. */
export function historyAction({source, owned, redirected, replace, changed}: HistoryDecision): HistoryAction {
  if (!owned) {
    return HISTORY_ACTION.NONE;
  }
  if (source === NAVIGATION_SOURCE.INITIAL) {
    return HISTORY_ACTION.REPLACE;
  }
  if (source === NAVIGATION_SOURCE.POP) {
    return redirected ? HISTORY_ACTION.REPLACE : HISTORY_ACTION.NONE;
  }
  if (!changed) {
    return HISTORY_ACTION.NONE;
  }
  return replace ? HISTORY_ACTION.REPLACE : HISTORY_ACTION.PUSH;
}

export function writeHistory(history: HistoryAdapter, path: string, action: HistoryAction) {
  if (action === HISTORY_ACTION.NONE || history.pathname() === path) {
    return;
  }
  if (action === HISTORY_ACTION.PUSH) {
    history.push(path);
  } else {
    history.replace(path);
  }
}
