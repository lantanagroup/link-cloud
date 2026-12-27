import type * as C from '../../core/api/contracts';
import {pullKey} from '../../core/onboarding/steps/poi/censusPull';
import {validatePoi} from '../../core/onboarding/steps/poi/validate';
import {isCheckComplete} from '../../core/onboarding/tasks/taskCheck';
import {sha256Hex} from '../../core/shared/sha256Hex';
import {TASK_COMPLETE, TASK_IN_PROGRESS} from '../../core/shared/appConstants';
import {CENSUS_LIST_KEYS} from '../../core/shared/censusConstants';

export const MOCK_LIST_PATIENT_COUNT = 23;

/** A list id the mock cannot find, so a pull reports that list as not located. */
export const MOCK_MISSING_LIST_ID = 'MISSING';

/** A list id the mock finds with no patients on it. */
export const MOCK_EMPTY_LIST_ID = 'EMPTY';

/** A username the mock cannot connect with, so a validation reports a failed connection. */
export const MOCK_BAD_USERNAME = 'bad';

export const MOCK_CERNER_FILES: C.CernerCensusFile[] = [
  {fileName: 'lantana_census_extract_20260101_080000.dat', readable: true, patientCount: 2, patients: [
    {id: 'P-1001', name: 'DOE, JANE', lastName: 'DOE', firstName: 'JANE', admitDate: '2026-01-01T07:30:00'},
    {id: 'P-1002', name: 'ROE, RICHARD', lastName: 'ROE', firstName: 'RICHARD', admitDate: '2026-01-01T07:45:00'}
  ]},
  {fileName: 'lantana_census_extract_20260101_100000.dat', readable: true, patientCount: 1, patients: [
    {id: 'P-1003', name: 'POE, EDGAR', lastName: 'POE', firstName: 'EDGAR', admitDate: '2026-01-01T09:15:00'}
  ]}
];

export interface MockCensusPull {
  allListsFound: boolean;
  failedListKey?: C.CensusListKey;
  fileCount?: number;
  patientCount?: number;
  usernameHash?: string;
  pulledOn: string;
  valuesKey: string;
}

export interface MockCensusReview {
  answer: C.CensusReviewAnswer;
  reviewedOn: string;
  valuesKey: string;
}

export async function mockCernerValidation(
  values: C.PoiTaskValues,
  username: string
): Promise<{pull: MockCensusPull; response: Pick<C.CernerCensusResponse, 'result' | 'allFilesRead' | 'files'>}> {
  const connected = username !== MOCK_BAD_USERNAME;
  const files = connected ? MOCK_CERNER_FILES : [];
  const pull: MockCensusPull = {
    allListsFound: connected,
    fileCount: files.length,
    patientCount: files.reduce((sum, file) => sum + file.patientCount, 0),
    usernameHash: await sha256Hex(username),
    pulledOn: new Date().toISOString(),
    valuesKey: pullKey(values)
  };
  const messageKey = connected ? 'onboarding:census.cerner.testSuccess' : 'onboarding:census.cerner.testFailure';
  return {pull, response: {result: {success: connected, messageKey}, allFilesRead: connected, files}};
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
    ...(pull && {censusPull: {allListsFound: pull.allListsFound, failedListKey: pull.failedListKey, fileCount: pull.fileCount, patientCount: pull.patientCount, pulledOn: pull.pulledOn, isCurrent: pull.valuesKey === key}}),
    ...(review && {censusReview: {answer: review.answer, reviewedOn: review.reviewedOn, isCurrent: review.valuesKey === key}})
  };
}
