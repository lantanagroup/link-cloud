import type * as C from '../../core/api/contracts';
import {validateFacility} from '../../core/onboarding/steps/facility-info/validate';
import {isCheckComplete} from '../../core/onboarding/tasks/taskCheck';
import {TASK_COMPLETE, TASK_IN_PROGRESS} from '../../core/shared/appConstants';

export function mockFacilityStatus(values: C.FacilityTaskValues, vendor: C.EhrVendor | undefined): Extract<C.TaskDisplayStatus, 'InProgress' | 'Complete'> {
  return vendor && isCheckComplete(validateFacility(values)) ? TASK_COMPLETE : TASK_IN_PROGRESS;
}
