import type * as C from '../../core/api/contracts';
import {pullKey} from '../../core/onboarding/steps/poi/censusPull';
import {validatePoi} from '../../core/onboarding/steps/poi/validate';
import {isCheckComplete} from '../../core/onboarding/tasks/taskCheck';
import {TASK_COMPLETE, TASK_IN_PROGRESS} from '../../core/shared/appConstants';
import {CENSUS_LIST_KEYS} from '../../core/shared/censusConstants';

export const MOCK_LIST_PATIENT_COUNT = 23;

/** A list id the mock cannot find, so a pull reports that list as not located. */
export const MOCK_MISSING_LIST_ID = 'MISSING';

/** A list id the mock finds with no patients on it. */
export const MOCK_EMPTY_LIST_ID = 'EMPTY';

export interface MockCensusPull {
  allListsFound: boolean;
  failedListKey?: C.CensusListKey;
  pulledOn: string;
  valuesKey: string;
}

export interface MockCensusReview {
  answer: C.CensusReviewAnswer;
  reviewedOn: string;
  valuesKey: string;
}

const listId = (values: C.PoiTaskValues, key: C.CensusListKey) => (values.patientListIds?.[key] ?? '').trim();

export function mockListPatientCount(values: C.PoiTaskValues, key: C.CensusListKey): number {
  return listId(values, key) === MOCK_EMPTY_LIST_ID ? 0 : MOCK_LIST_PATIENT_COUNT;
}

export function mockCensusPull(values: C.PoiTaskValues): {pull: MockCensusPull; lists: C.CensusPullResponse['lists']} {
  const lists = CENSUS_LIST_KEYS.map(key =>
    listId(values, key) === MOCK_MISSING_LIST_ID ? {listKey: key, found: false} : {listKey: key, found: true, patientCount: mockListPatientCount(values, key)}
  );
  const failed = lists.find(list => !list.found);
  const pull: MockCensusPull = {allListsFound: !failed, failedListKey: failed?.listKey, pulledOn: new Date().toISOString(), valuesKey: pullKey(values)};
  return {pull, lists};
}

/** The BFF's completion rule for the Poi task: a current pull that found every list and a current "valid" answer. */
export function mockPoiStatus(
  values: C.PoiTaskValues,
  pull: MockCensusPull | undefined,
  review: MockCensusReview | undefined
): Extract<C.TaskDisplayStatus, 'InProgress' | 'Complete'> {
  const key = pullKey(values);
  const complete = pull?.allListsFound === true && pull.valuesKey === key && review?.answer === 'Valid' && review.valuesKey === key;
  return complete && isCheckComplete(validatePoi(values)) ? TASK_COMPLETE : TASK_IN_PROGRESS;
}

export function mockPoiEvidence(values: C.PoiTaskValues, pull: MockCensusPull | undefined, review: MockCensusReview | undefined): C.TaskEvidence {
  const key = pullKey(values);
  return {
    ...(pull && {censusPull: {allListsFound: pull.allListsFound, failedListKey: pull.failedListKey, pulledOn: pull.pulledOn, isCurrent: pull.valuesKey === key}}),
    ...(review && {censusReview: {answer: review.answer, reviewedOn: review.reviewedOn, isCurrent: review.valuesKey === key}})
  };
}
