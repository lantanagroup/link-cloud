import type {ServerTaskValues} from '../../../api/contracts';
import type {ConnectionOutcome, RecheckReason, ServerStepProps} from './types';
import {RECHECK, SERVER_FIELD, STALE_TEST_KEY} from './constants';

const VALUE_FIELDS = Object.values(SERVER_FIELD);

/** The test depends on the base URL alone, as in the BFF. */
export function connectionKey(values: ServerTaskValues): string {
  return JSON.stringify([(values.fhirServerBaseUrl ?? '').trim()]);
}

export function initialOutcome(task: ServerStepProps['task']): ConnectionOutcome | null {
  const test = task.evidence.connectionTest;
  if (!test) {
    return null;
  }
  return test.isCurrent
    ? {
        valuesKey: connectionKey(task.values),
        url: task.values.fhirServerBaseUrl,
        testedOn: test.testedOn,
        success: test.success
      }
    : {valuesKey: STALE_TEST_KEY, testedOn: test.testedOn, success: test.success};
}

export function changedFields(values: ServerTaskValues, completed: ServerTaskValues): Array<keyof ServerTaskValues> {
  return VALUE_FIELDS.filter(name => values[name] !== completed[name]);
}

export function recheckReason(lastTest: ConnectionOutcome | null, valuesKey: string, url: string | undefined): RecheckReason | null {
  if (!lastTest?.success || lastTest.valuesKey === valuesKey) {
    return null;
  }
  return lastTest.url !== undefined && lastTest.url !== url ? RECHECK.URL : RECHECK.SETTINGS;
}
