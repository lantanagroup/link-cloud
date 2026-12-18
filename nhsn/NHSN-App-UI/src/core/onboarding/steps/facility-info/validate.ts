import type {FacilityTaskValues} from '../../../api/contracts';
import {TaskChecker, type TaskCheck} from '../../tasks/taskCheck';

/** Field paths, as the BFF's FacilityTaskHandler names them. */
export const FACILITY_FIELD = {
  timeZone: 'timeZone',
  reportingPlanAcknowledged: 'reportingPlanAcknowledged'
} as const;

/**
 * Client rules for Facility Details, mirroring FacilityTaskHandler: a time zone and the reporting
 * plan acknowledgement are required. The vendor and facility name are the facility's, set outside
 * this task, so they are not checked here. The time zone is picked from the BFF's own list, so an
 * `invalidOption` can only come back from the BFF.
 */
export function validateFacility(values: FacilityTaskValues): TaskCheck {
  const checker = new TaskChecker();
  checker.requireText(FACILITY_FIELD.timeZone, values.timeZone);
  if (values.reportingPlanAcknowledged !== true) {
    checker.missing(FACILITY_FIELD.reportingPlanAcknowledged);
  }
  return checker.result();
}
