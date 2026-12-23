import {isIntInRange, isoDurationParts} from '../../tasks/rules';
import {REQUIRED_CODE, TASK_ERROR, type TaskErrors} from '../../tasks/taskCheck';
import type {LagDraft, LagPart, LagParts} from './types';
import {LAG_LIMITS, LAG_PART, LAG_PARTS, lagPartPath} from './constants';

export function lagParts(duration: string | undefined): LagParts {
  return (duration ? isoDurationParts(duration) : null) ?? {[LAG_PART.DAYS]: 0, [LAG_PART.HOURS]: 0, [LAG_PART.MINUTES]: 0};
}

/** No lag is left unset; the BFF writes it as zero. */
export function lagDuration(parts: LagParts): string | undefined {
  const {days, hours, minutes} = parts;
  return days === 0 && hours === 0 && minutes === 0 ? undefined : `P${days}DT${hours}H${minutes}M`;
}

/** A cleared or out-of-range box stays in the draft; the duration keeps its last good value. */
export function changeLagPart(
  duration: string | undefined,
  draft: LagDraft,
  part: LagPart,
  value: number | ''
): {duration: string | undefined; draft: LagDraft} {
  const rest = {...draft};
  delete rest[part];
  if (value === '' || !isIntInRange(value, LAG_LIMITS[part])) {
    return {duration, draft: {...rest, [part]: value}};
  }
  return {duration: lagDuration({...lagParts(duration), [part]: value}), draft: rest};
}

function lagPartError(part: LagPart, value: number | ''): string {
  if (value === '') {
    return REQUIRED_CODE;
  }
  return part === LAG_PART.DAYS && value < 0 ? TASK_ERROR.invalidFormat : TASK_ERROR.outOfRange;
}

export function lagScreenErrors(draft: LagDraft): TaskErrors {
  const errors: TaskErrors = {};
  LAG_PARTS.forEach(part => {
    const value = draft[part];
    if (value !== undefined) {
      errors[lagPartPath(part)] = lagPartError(part, value);
    }
  });
  return errors;
}

export function isZeroLag(duration: string | undefined, draft: LagDraft): boolean {
  return Object.keys(draft).length === 0 && lagDuration(lagParts(duration)) === undefined;
}
