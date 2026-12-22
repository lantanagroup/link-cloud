import {LuCheck, LuCircle} from 'react-icons/lu';
import type {IconType} from 'react-icons';
import {HalfCircleIcon} from '../../../fields';
import type {BadgeTone} from '../../../fields';

export const FACILITY_STATUS = {
  READY: 'ready',
  PROGRESS: 'progress',
  COMPLETE: 'complete',
  ERRORS: 'errors',
  EDITING: 'editing'
} as const;
export type FacilityStatus = (typeof FACILITY_STATUS)[keyof typeof FACILITY_STATUS];

const STATUS_CLASS = {WARNING: 'nhsn-link__facility-status--warning', ERROR: 'nhsn-link__facility-status--error'} as const;

/** The status badge. `labelKey` is in the onboarding namespace; `{{count}}` is the error count. */
export const FACILITY_STATUS_BADGE: Record<FacilityStatus, {tone: BadgeTone; icon: IconType; labelKey: string; className?: string}> = {
  [FACILITY_STATUS.READY]: {tone: 'neutral', icon: LuCircle, labelKey: 'dashboard.status.ready'},
  [FACILITY_STATUS.PROGRESS]: {tone: 'neutral', icon: HalfCircleIcon, className: STATUS_CLASS.WARNING, labelKey: 'dashboard.status.progress'},
  [FACILITY_STATUS.COMPLETE]: {tone: 'success', icon: LuCheck, labelKey: 'dashboard.status.complete'},
  [FACILITY_STATUS.ERRORS]: {tone: 'danger', icon: HalfCircleIcon, className: STATUS_CLASS.ERROR, labelKey: 'facilityDetails.errorsToFix'},
  [FACILITY_STATUS.EDITING]: {tone: 'neutral', icon: HalfCircleIcon, className: STATUS_CLASS.WARNING, labelKey: 'facilityDetails.editing.status'}
};

/** Tasks that stay locked while Facility Details is incomplete, in dashboard order. Keys under `dashboard.tasks`. */
export const FACILITY_BLOCKED_TASKS = ['server', 'hsloc', 'encounter', 'poi', 'identity', 'mrn'] as const;
