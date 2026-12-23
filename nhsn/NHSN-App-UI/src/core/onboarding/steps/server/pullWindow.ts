import {isPullTime, isPullTimeOrderValid} from '../../tasks/rules';
import {trimmed} from '../../tasks/taskCheck';
import type {PullWindowState} from './types';
import {PULL_WINDOW} from './constants';

export function pullWindowState(min: string | undefined, max: string | undefined): PullWindowState {
  const start = trimmed(min);
  const end = trimmed(max);
  if (start === null && end === null) {
    return PULL_WINDOW.NONE;
  }
  return start !== null && end !== null && isPullTime(start) && isPullTime(end) && isPullTimeOrderValid(start, end)
    ? PULL_WINDOW.SET
    : PULL_WINDOW.PARTIAL;
}
