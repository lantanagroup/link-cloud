import type {
  EncounterTaskValues,
  FacilityTaskValues,
  HslocTaskValues,
  IdentityTaskValues,
  OnboardingTaskDetail,
  PoiTaskValues,
  ServerTaskValues,
  TaskEvidence
} from '../../../api/contracts';
import {TASK_DISPLAY_STATUS, TASK_KEY} from '../../../shared/appConstants';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';
import {CENSUS_REVIEW_VALID, IDENTITY_METHOD, timeZoneName} from '../../../shared/taskValues';
import type {TaskId} from '../../taskSteps';

/** The line under a task's name: a translation key and its values. */
export interface TaskSummary {
  key: string;
  values?: Record<string, string | number | Date>;
}

/**
 * What a task holds so far, read from its saved values and evidence, as the design's `subline` words
 * it. A task not loaded yet, or one with nothing saved, says what it asks for.
 */
export function taskSummary(task: TaskId, detail: OnboardingTaskDetail | undefined): TaskSummary {
  const values = detail?.values ?? undefined;
  switch (task) {
    case TASK_KEY.FACILITY:
      return facilitySummary(values as FacilityTaskValues | undefined);
    case TASK_KEY.SERVER:
      return serverSummary(values as ServerTaskValues | undefined, detail?.evidence);
    case TASK_KEY.HSLOC:
      return hslocSummary(values as HslocTaskValues | undefined);
    case TASK_KEY.ENCOUNTER:
      return encounterSummary(values as EncounterTaskValues | undefined);
    case TASK_KEY.POI:
      return poiSummary(values as PoiTaskValues | undefined, detail?.evidence);
    case TASK_KEY.IDENTITY:
      return identitySummary(values as IdentityTaskValues | undefined);
    case TASK_KEY.MRN:
      return {key: detail?.status === TASK_DISPLAY_STATUS.COMPLETE ? 'dashboard.summary.mrnSet' : 'dashboard.summary.mrn'};
    case TASK_KEY.TEST:
      return {key: 'dashboard.summary.test'};
    case TASK_KEY.STATUS:
      return {key: 'dashboard.summary.status'};
  }
}

function filled(value: string | undefined): boolean {
  return Boolean(value?.trim());
}

function facilitySummary(values: FacilityTaskValues | undefined): TaskSummary {
  if (!values?.timeZone) {
    return {key: 'dashboard.summary.facility'};
  }
  const zone = timeZoneName(values.timeZone);
  return values.vendor
    ? {key: 'dashboard.summary.facilityVendor', values: {vendor: values.vendor, zone}}
    : {key: 'dashboard.summary.facilityZone', values: {zone}};
}

function serverSummary(values: ServerTaskValues | undefined, evidence: TaskEvidence | undefined): TaskSummary {
  const test = evidence?.connectionTest;
  if (test?.success && test.isCurrent) {
    return {key: 'dashboard.summary.serverTested', values: {date: new Date(test.testedOn)}};
  }
  return {key: filled(values?.fhirServerBaseUrl) ? 'dashboard.summary.serverReady' : 'dashboard.summary.server'};
}

function hslocSummary(values: HslocTaskValues | undefined): TaskSummary {
  const rows = (values?.mappings ?? []).filter(row => filled(row.sourceCode) || filled(row.hslocCode));
  if (!rows.length) {
    return {key: 'dashboard.summary.hsloc'};
  }
  const mapped = rows.filter(row => filled(row.sourceCode) && filled(row.hslocCode)).length;
  return {key: 'dashboard.summary.hslocMapped', values: {mapped, total: rows.length}};
}

function encounterSummary(values: EncounterTaskValues | undefined): TaskSummary {
  const count = (values?.mappings ?? []).filter(row => filled(row.system) || filled(row.code) || filled(row.encounterType)).length;
  return count ? {key: 'dashboard.summary.encounterCodes', values: {count}} : {key: 'dashboard.summary.encounter'};
}

function poiSummary(values: PoiTaskValues | undefined, evidence: TaskEvidence | undefined): TaskSummary {
  const pull = evidence?.censusPull;
  const review = evidence?.censusReview;
  if (pull?.allListsFound && pull.isCurrent && review?.answer === CENSUS_REVIEW_VALID && review.isCurrent) {
    return {key: 'dashboard.summary.poiValid', values: {total: CENSUS_LIST_KEYS.length}};
  }
  const count = Object.values(values?.patientListIds ?? {}).filter(filled).length;
  return count ? {key: 'dashboard.summary.poiIds', values: {count, total: CENSUS_LIST_KEYS.length}} : {key: 'dashboard.summary.poi'};
}

function identitySummary(values: IdentityTaskValues | undefined): TaskSummary {
  if (values?.hasMultipleFacilities === false) {
    return {key: 'dashboard.summary.identityOne'};
  }
  if (!values?.hasMultipleFacilities) {
    return {key: 'dashboard.summary.identity'};
  }
  return values.method === IDENTITY_METHOD.MANAGING_ORG
    ? {key: 'dashboard.summary.identityOrgs', values: {count: values.managingOrganizationIds?.filter(filled).length ?? 0}}
    : {key: 'dashboard.summary.identitySeveral'};
}
