import {censusFrequencyMinutes, isIntInRange} from '../../tasks/rules';
import {REQUIRED_CODE, TASK_ERROR, type TaskErrors} from '../../tasks/taskCheck';
import {FREQUENCY_LIMITS, FREQUENCY_PART, FREQUENCY_PARTS, frequencyPartPath, MINUTES_PER_HOUR} from './constants';

export type FrequencyPart = (typeof FREQUENCY_PARTS)[number];
export type FrequencyParts = Record<FrequencyPart, number>;
export type FrequencyDraft = Partial<Record<FrequencyPart, number | ''>>;
export type FrequencyBoxes = Record<FrequencyPart, number | ''>;

/** Undefined while no frequency is set, or while it is not in the PT#H#M shape. */
export function frequencyParts(duration: string | undefined): FrequencyParts | undefined {
  const total = duration ? censusFrequencyMinutes(duration) : null;
  return total === null ? undefined : {hours: Math.floor(total / MINUTES_PER_HOUR), minutes: total % MINUTES_PER_HOUR};
}

export function frequencyDuration({hours, minutes}: FrequencyParts): string {
  return `PT${hours}H${minutes}M`;
}

export function frequencyBoxes(duration: string | undefined, draft: FrequencyDraft): FrequencyBoxes {
  const parts = frequencyParts(duration);
  return {
    hours: draft.hours ?? parts?.hours ?? '',
    minutes: draft.minutes ?? parts?.minutes ?? ''
  };
}

/** A cleared or out-of-range box stays in the draft; the duration keeps its last good value. */
export function changeFrequencyPart(
  duration: string | undefined,
  draft: FrequencyDraft,
  part: FrequencyPart,
  value: number | ''
): {duration: string | undefined; draft: FrequencyDraft} {
  const rest = {...draft};
  delete rest[part];
  if (value === '' || !isIntInRange(value, FREQUENCY_LIMITS[part])) {
    return {duration, draft: {...rest, [part]: value}};
  }
  const current = frequencyParts(duration) ?? {[FREQUENCY_PART.HOURS]: 0, [FREQUENCY_PART.MINUTES]: 0};
  return {duration: frequencyDuration({...current, [part]: value}), draft: rest};
}

export function frequencyScreenErrors(draft: FrequencyDraft): TaskErrors {
  const errors: TaskErrors = {};
  FREQUENCY_PARTS.forEach(part => {
    const value = draft[part];
    if (value !== undefined) {
      errors[frequencyPartPath(part)] = value === '' ? REQUIRED_CODE : TASK_ERROR.outOfRange;
    }
  });
  return errors;
}
