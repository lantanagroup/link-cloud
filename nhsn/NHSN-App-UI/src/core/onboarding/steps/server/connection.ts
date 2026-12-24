import type {TFunction} from 'i18next';
import type {ServerTaskValues} from '../../../api/contracts';
import type {ConnectionOutcome, RecheckReason, ServerStepProps} from './types';
import {RECHECK, SERVER_FIELD, STALE_TEST_KEY, TESTED_AT_ENGLISH_LOCALE, TESTED_AT_FORMAT} from './constants';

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
        success: test.success,
        detail: test.detail
      }
    : {valuesKey: STALE_TEST_KEY, testedOn: test.testedOn, success: test.success, detail: test.detail};
}

export function formatTestedAt(testedOn: string, language: string): string {
  const locale = language.startsWith('en') ? TESTED_AT_ENGLISH_LOCALE : language;
  return new Intl.DateTimeFormat(locale, TESTED_AT_FORMAT).format(new Date(testedOn));
}

export function connectionErrorReport(outcome: ConnectionOutcome, t: TFunction<'onboarding'>, language: string): string {
  const plain = {interpolation: {escapeValue: false}};
  return [
    t('server.test.errorFile.heading'),
    t('server.test.errorFile.testedAt', {time: formatTestedAt(outcome.testedOn, language), ...plain}),
    t('server.test.errorFile.baseUrl', {url: outcome.url ?? '', ...plain}),
    t('server.test.errorFile.outcome'),
    outcome.detail ? t('server.test.errorFile.detail', {detail: outcome.detail, ...plain}) : t('server.test.errorFile.noDetail')
  ].join('\n');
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
