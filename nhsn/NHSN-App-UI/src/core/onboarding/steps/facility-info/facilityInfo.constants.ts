import type {ReportingPlan, ReportingPlanMeasure} from '../../../api/contracts';
import type {TaskStatus} from '../../../fields';
import {TASK_STATUS} from '../../../shared/appConstants';

export const FACILITY_TASK = 'Facility';

export const WHO_ICON_SIZE = 14;

export const FACILITY_STATUS = {
  READY: 'ready',
  PROGRESS: 'progress',
  COMPLETE: 'complete',
  ERRORS: 'errors',
  EDITING: 'editing'
} as const;
export type FacilityStatus = (typeof FACILITY_STATUS)[keyof typeof FACILITY_STATUS];

/** The status chip: the task state whose mark it shows, and its label. `labelKey` is in the onboarding namespace; `{{count}}` is the error count. */
export const FACILITY_STATUS_CHIP: Record<FacilityStatus, {status: TaskStatus; labelKey: string}> = {
  [FACILITY_STATUS.READY]: {status: TASK_STATUS.NONE, labelKey: 'dashboard.status.ready'},
  [FACILITY_STATUS.PROGRESS]: {status: TASK_STATUS.PROGRESS, labelKey: 'dashboard.status.progress'},
  [FACILITY_STATUS.COMPLETE]: {status: TASK_STATUS.DONE, labelKey: 'dashboard.status.complete'},
  [FACILITY_STATUS.ERRORS]: {status: TASK_STATUS.ERRORS, labelKey: 'facilityDetails.errorsToFix'},
  [FACILITY_STATUS.EDITING]: {status: TASK_STATUS.PROGRESS, labelKey: 'facilityDetails.editing.status'}
};

/** Tasks that stay locked while Facility Details is incomplete, in dashboard order. Keys under `dashboard.tasks`. */
export const FACILITY_BLOCKED_TASKS = ['server', 'hsloc', 'encounter', 'poi', 'identity', 'mrn'] as const;

const SAMPLE_PLAN_MONTHS = 6;

const SAMPLE_PLAN_MEASURES: ReportingPlanMeasure[] = [
  {name: 'Glycemic Control Module', frequency: 'Monthly'},
  {name: 'Sepsis Surveillance', frequency: 'Monthly'},
  {name: 'Respiratory Pathogens Surveillance (RPS)', frequency: 'Daily'},
  {name: 'Bacteremia & Fungemia Surveillance', frequency: 'Monthly'},
  {name: 'C. Difficile Infection', frequency: null}
];

/**
 * TEMPORARY, development builds only: a sample plan shown when the BFF returns no rows, so a facility
 * without a reporting plan can still be taken through onboarding. A production build never shows it:
 * the check below is replaced by a constant at build time. Remove it, and the alert that stands in for
 * it, once real plans exist for every facility.
 */
export const isSamplePlanEnabled = () => process.env.NODE_ENV !== 'production';

export function buildSamplePlan(from: Date): ReportingPlan {
  return {
    rows: Array.from({length: SAMPLE_PLAN_MONTHS}, (_, offset) => {
      const month = new Date(from.getFullYear(), from.getMonth() + offset, 1);
      return {
        month: month.toLocaleString('en-US', {month: 'long'}),
        monthNumber: month.getMonth() + 1,
        year: month.getFullYear(),
        measures: SAMPLE_PLAN_MEASURES.slice(0, Math.min(offset + 1, SAMPLE_PLAN_MEASURES.length))
      };
    })
  };
}
