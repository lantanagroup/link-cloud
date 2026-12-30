/**
 * How a patient's validation went, as the Report service keeps it once validation has run: whether it
 * passed, and how many validation messages it produced.
 *
 * Deliberately not a status. A patient that did not pass validation is still submitted, so this is shown
 * beside the Reporting Status and never in its failure colour. See patient-reporting-status.ts.
 */
export interface ValidationOutcomeDisplay {
  label: string;
  /** Defined in styles/patient-reporting-status.scss. */
  class: string;
}

const PASSED: ValidationOutcomeDisplay = { label: 'Passed', class: 'validation-outcome validation-outcome-passed' };
const NOT_PASSED: ValidationOutcomeDisplay = { label: 'Not passed', class: 'validation-outcome validation-outcome-notPassed' };

/** How to show the outcome, or undefined for a patient that has not been validated. */
export function validationOutcomeDisplay(passed: boolean | null | undefined): ValidationOutcomeDisplay | undefined {
  if (passed === true) return PASSED;
  if (passed === false) return NOT_PASSED;
  return undefined;
}

/** "No messages", "1 message" or "12 messages"; an empty string when the count was not recorded. */
export function validationMessageCountLabel(count: number | null | undefined): string {
  if (count === null || count === undefined) return '';
  if (count === 0) return 'No messages';
  return count === 1 ? '1 message' : `${count} messages`;
}
