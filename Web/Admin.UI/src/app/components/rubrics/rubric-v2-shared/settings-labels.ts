import { IRubricSettings, RubricCheckType, RubricDimension } from '../../../interfaces/validation/rubric.interface';
import { SelectOption } from '../../core/select/select.component';
import { checkTypeLabel, dimensionLabel } from '../rubric-display';

// The names of check types and dimensions as the Validation service gives them in its settings
// (checkTypes[].label/description, dimensionDetails[]), so the screens do not keep their own copy.
// The labels in ../rubric-display.ts are used only when the settings could not be read, or name a code
// the service does not list.

type Settings = IRubricSettings | null | undefined;

/** How long a screen waits before asking for the settings a second time, quietly: most failures are brief. */
export const SETTINGS_RETRY_MS = 2000;

export function checkTypeName(type: RubricCheckType, settings: Settings): string {
  return settings?.checkTypes?.find(t => t.type === type)?.label || checkTypeLabel(type);
}

export function checkTypeDescription(type: RubricCheckType, settings: Settings): string | undefined {
  return settings?.checkTypes?.find(t => t.type === type)?.description || undefined;
}

export function dimensionName(dimension: RubricDimension, settings: Settings): string {
  return settings?.dimensionDetails?.find(d => d.code === dimension)?.label || dimensionLabel(dimension);
}

export function dimensionDescription(dimension: RubricDimension, settings: Settings): string | undefined {
  return settings?.dimensionDetails?.find(d => d.code === dimension)?.description || undefined;
}

/** A check type as a dropdown choice: its name, and the service's one-line description under it. */
export function checkTypeOption(type: RubricCheckType, settings: Settings): SelectOption<RubricCheckType> {
  return { value: type, label: checkTypeName(type, settings), description: checkTypeDescription(type, settings) };
}

export function dimensionOption(dimension: RubricDimension, settings: Settings): SelectOption<RubricDimension> {
  return { value: dimension, label: dimensionName(dimension, settings) };
}
