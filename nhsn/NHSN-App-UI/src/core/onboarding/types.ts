import type {EhrVendor, MrnIntake, OnboardingTaskDetail, OnboardingTaskKey} from '../api/contracts';
import {DASHBOARD_TAB, ONBOARDING_STEP_NUMBERS, STEP_ID} from '../shared/appConstants';
import type {TaskId} from './taskSteps';
import type {INVALID_CHARACTERS_CODE, REQUIRED_CODE, TASK_ERROR} from './tasks/taskCheck';

/** A tab of the onboarding sub-nav: the dashboard or a numbered step. */
export type NavTabId = typeof DASHBOARD_TAB | (typeof ONBOARDING_STEP_NUMBERS)[number];

export const STEP_IDS = [
  STEP_ID.WELCOME,
  STEP_ID.DASHBOARD,
  STEP_ID.FACILITY_INFO,
  STEP_ID.FHIR,
  STEP_ID.HSLOC,
  STEP_ID.ENCOUNTER,
  STEP_ID.SUMMARY
] as const;

export type StepId = (typeof STEP_IDS)[number];

export function isStepId(value: string): value is StepId {
  return (STEP_IDS as readonly string[]).includes(value);
}

export interface StepView {
  stepId: StepId;
  view: string;
  params?: Record<string, string>;
}

export interface StepTarget {
  stepId: StepId;
}

export const DRAFT_SCHEMA_VERSION = 2;

export interface FacilityInfoDraft {
  timeZone?: string;
  vendor?: EhrVendor;
}

export interface ReportingPlanDraft {
  reviewed?: boolean;
}

export interface FhirDraft {
  fhirServerBaseUrl?: string;
  maxConcurrentRequests?: number;
  maxRetries?: number;
  minAcquisitionPullTime?: string;
  maxAcquisitionPullTime?: string;
  lagDuration?: string;
  connectionTested?: boolean;
}

export interface FacilityDraft {
  schemaVersion: number;
  currentStepId: StepId;
  currentView?: StepView;
  unlockedStepIds: StepId[];

  facilityInfo: FacilityInfoDraft;
  reportingPlan: ReportingPlanDraft;
  fhir: FhirDraft;
  mrnIntake?: MrnIntake;
}

export function createEmptyDraft(): FacilityDraft {
  return {
    schemaVersion: DRAFT_SCHEMA_VERSION,
    currentStepId: STEP_ID.WELCOME,
    unlockedStepIds: [STEP_ID.WELCOME],
    facilityInfo: {},
    reportingPlan: {},
    fhir: {}
  };
}

/**
 * Applied on every read. An older bundle must survive a newer draft and vice
 * versa, so this fills gaps rather than rejecting what it does not recognize.
 */
export function migrateDraft(raw: unknown): FacilityDraft {
  const empty = createEmptyDraft();
  if (!raw || typeof raw !== 'object') {
    return empty;
  }

  const incoming = raw as Partial<FacilityDraft>;
  const merged: FacilityDraft = {
    ...empty,
    ...incoming,
    schemaVersion: DRAFT_SCHEMA_VERSION,
    facilityInfo: {...empty.facilityInfo, ...incoming.facilityInfo},
    reportingPlan: {...empty.reportingPlan, ...incoming.reportingPlan},
    fhir: {...empty.fhir, ...withoutNulls(incoming.fhir)}
  };

  merged.unlockedStepIds = (incoming.unlockedStepIds ?? empty.unlockedStepIds).filter(isStepId);
  if (!merged.unlockedStepIds.includes(STEP_ID.WELCOME)) {
    merged.unlockedStepIds.unshift('welcome');
  }
  if (!isStepId(merged.currentStepId)) {
    merged.currentStepId = STEP_ID.WELCOME;
  }
  if (merged.currentView && !isStepId(merged.currentView.stepId)) {
    delete merged.currentView;
  }

  return merged;
}

/** The BFF sends unset fields as `null`; the draft types use absent. */
function withoutNulls<T extends object>(section: T | undefined): Partial<T> {
  if (!section || typeof section !== 'object') {
    return {};
  }
  return Object.fromEntries(Object.entries(section).filter(([, value]) => value !== null)) as Partial<T>;
}

/** How a step sits in the shared onboarding shell; a step without one is drawn without the shell. */
export interface StepNav {
  /** The SubNav tab the screen belongs to. */
  tab: NavTabId;
  /** The task link underlined in that tab. */
  task?: TaskId;
  /** Class of the shell's outer element, which the layout CSS targets. */
  frameClass: string;
}

/** Why the facility name modal refuses a name; each is a key under onboarding:facilityNameModal. */
export type FacilityNameError = typeof REQUIRED_CODE | typeof TASK_ERROR.tooLong | typeof INVALID_CHARACTERS_CODE;

export interface TaskDetailsState {
  details: ReadonlyMap<OnboardingTaskKey, OnboardingTaskDetail>;
  loading: boolean;
  failed: boolean;
  retry: () => void;
}
