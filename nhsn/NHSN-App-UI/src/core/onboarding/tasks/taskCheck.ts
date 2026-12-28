import {MAX_TASK_ROWS, MAX_TASK_TEXT_LENGTH} from './rules';

/** UI-only code for an empty required value. The BFF has none: it saves a draft and keeps the task In Progress. */
export const REQUIRED_CODE = 'required';

/** UI-only code for a facility name with <, > or hidden characters. The BFF sends invalidFormat for it. */
export const INVALID_CHARACTERS_CODE = 'invalidCharacters';

/** UI-only codes: the BFF accepts these URLs. */
export const INSECURE_URL_CODE = 'insecureUrl';
export const SERVER_PAGE_URL_CODE = 'serverPageUrl';

/** Error codes, as the BFF names them (OnboardingTaskErrorCodes). */
export const TASK_ERROR = {
  invalidFormat: 'invalidFormat',
  invalidUrl: 'invalidUrl',
  outOfRange: 'outOfRange',
  invalidTime: 'invalidTime',
  pullTimeOrder: 'pullTimeOrder',
  invalidDuration: 'invalidDuration',
  invalidFhirId: 'invalidFhirId',
  invalidOption: 'invalidOption',
  duplicateRow: 'duplicateRow',
  contradictoryRule: 'contradictoryRule',
  tooLong: 'tooLong',
  tooManyRows: 'tooManyRows'
} as const;

/** Field path to one error code. Paths match the BFF's: `timeZone`, `mappings[3].hslocCode`. */
export type TaskErrors = Record<string, string>;

/** What a task's `validate` returns. */
export interface TaskCheck {
  /** Bad values. While any is present the task is not saved at all. */
  errors: TaskErrors;
  /** Paths of required values that are still empty. Saved as a draft; the task is not complete. */
  missing: string[];
}

/** A cleared box is an error to show, but it blocks neither saving nor leaving. */
export function hasFormatErrors(check: TaskCheck): boolean {
  return Object.values(check.errors).some(code => code !== REQUIRED_CODE);
}

/** Nothing bad and nothing missing: the BFF will write this task to Link. */
export function isCheckComplete(check: TaskCheck): boolean {
  return Object.keys(check.errors).length === 0 && check.missing.length === 0;
}

export function rowField(list: string, index: number, field: string): string {
  return `${list}[${index}].${field}`;
}

export function trimmed(value: string | null | undefined): string | null {
  const text = value?.trim();
  return text ? text : null;
}

/** Collects one validation run, the way TaskValidation does on the BFF. */
export class TaskChecker {
  private readonly errors: TaskErrors = {};
  private readonly missingFields = new Set<string>();

  /** The first error for a field is the one shown. */
  error(field: string, code: string): void {
    this.errors[field] ??= code;
  }

  missing(field: string): void {
    this.missingFields.add(field);
  }

  /** Returns the trimmed value, or null when blank (and marks it missing). */
  requireText(field: string, value: string | null | undefined, maxLength = MAX_TASK_TEXT_LENGTH): string | null {
    const text = this.optionalText(field, value, maxLength);
    if (text === null) {
      this.missing(field);
    }
    return text;
  }

  optionalText(field: string, value: string | null | undefined, maxLength = MAX_TASK_TEXT_LENGTH): string | null {
    const text = trimmed(value);
    if (text !== null && text.length > maxLength) {
      this.error(field, TASK_ERROR.tooLong);
    }
    return text;
  }

  rowCount(field: string, count: number): void {
    if (count > MAX_TASK_ROWS) {
      this.error(field, TASK_ERROR.tooManyRows);
    }
  }

  /** Flags every row whose key repeats an earlier row's, ignoring case. Rows with a null key are skipped. */
  duplicates<T>(rows: readonly T[], keyOf: (row: T) => string | null, fieldOf: (index: number) => string): void {
    const seen = new Set<string>();
    rows.forEach((row, index) => {
      const key = keyOf(row)?.toLowerCase();
      if (key === undefined) {
        return;
      }
      if (seen.has(key)) {
        this.error(fieldOf(index), TASK_ERROR.duplicateRow);
      }
      seen.add(key);
    });
  }

  result(): TaskCheck {
    return {errors: {...this.errors}, missing: [...this.missingFields]};
  }
}

/** Key of a row made of several required parts; null while any part is blank. */
export function rowKey(...parts: Array<string | null | undefined>): string | null {
  const values = parts.map(trimmed);
  return values.some(value => value === null) ? null : values.join('\u001f');
}
