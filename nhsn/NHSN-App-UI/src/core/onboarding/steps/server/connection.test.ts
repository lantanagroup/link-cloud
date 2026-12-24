import {describe, expect, it} from 'vitest';
import {RECHECK, STALE_TEST_KEY} from './constants';
import type {ServerStepProps} from './types';
import i18n from 'i18next';
import bundledOnboarding from '../../../localization/bundled/onboarding.json';
import {changedFields, connectionErrorReport, connectionKey, formatTestedAt, initialOutcome, recheckReason} from './connection';
import {SERVER_TASK} from '../../../shared/appConstants';

const URL = 'https://fhir.example.org/R4';

function task(connectionTest?: {success: boolean; testedOn: string; isCurrent: boolean; detail?: string}): ServerStepProps['task'] {
  return {
    key: SERVER_TASK,
    status: 'InProgress',
    rowVersion: null,
    values: {fhirServerBaseUrl: URL, authAcknowledged: true},
    evidence: {connectionTest}
  };
}

describe('connectionKey', () => {
  it('ignores the IT-authentication tick', () => {
    expect(connectionKey({fhirServerBaseUrl: URL, authAcknowledged: true})).toBe(connectionKey({fhirServerBaseUrl: URL}));
  });

  it('changes with the base URL only', () => {
    expect(connectionKey({fhirServerBaseUrl: URL, maxRetries: 3})).toBe(connectionKey({fhirServerBaseUrl: URL, maxRetries: 4}));
    expect(connectionKey({fhirServerBaseUrl: 'https://other'})).not.toBe(connectionKey({fhirServerBaseUrl: URL}));
  });
});

describe('initialOutcome', () => {
  it('is null when no test has run', () => {
    expect(initialOutcome(task())).toBeNull();
  });

  it('ties a current test to the values it ran against', () => {
    const current = task({success: true, testedOn: '2026-12-18T09:00:00Z', isCurrent: true});
    expect(initialOutcome(current)).toMatchObject({valuesKey: connectionKey(current.values), url: URL, success: true});
  });

  it('keeps an out-of-date test from matching any values', () => {
    expect(initialOutcome(task({success: true, testedOn: '2026-12-18T09:00:00Z', isCurrent: false}))).toEqual({
      valuesKey: STALE_TEST_KEY,
      testedOn: '2026-12-18T09:00:00Z',
      success: true
    });
  });

  it('keeps the server message of a failed test, current or not', () => {
    const detail = 'The FHIR server at https://fhir.example.org/R4/metadata responded with HTTP 401 (Unauthorized).';
    expect(initialOutcome(task({success: false, testedOn: '2026-12-18T09:00:00Z', isCurrent: true, detail}))?.detail).toBe(detail);
    expect(initialOutcome(task({success: false, testedOn: '2026-12-18T09:00:00Z', isCurrent: false, detail}))?.detail).toBe(detail);
  });
});

describe('connectionErrorReport', () => {
  const t = () => {
    i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
    return i18n.getFixedT('en-US', 'onboarding');
  };
  const failed = {valuesKey: 'a', url: URL, testedOn: '2026-12-18T09:00:00Z', success: false};

  it('lists the base URL, the outcome and the server message', () => {
    const report = connectionErrorReport({...failed, detail: 'Timed out after 30 seconds.'}, t(), 'en-US');
    expect(report.split('\n')).toEqual([
      'NHSNLink server connection test',
      `Tested at: ${formatTestedAt(failed.testedOn, 'en-US')}`,
      `FHIR Server Base URL: ${URL}`,
      'Outcome: Connection Failed',
      'Details: Timed out after 30 seconds.'
    ]);
  });

  it('says no details were returned when there is no server message', () => {
    expect(connectionErrorReport(failed, t(), 'en-US')).toContain('Details: none returned by the server');
  });
});

describe('changedFields', () => {
  it('lists the values that differ, including ones added or cleared', () => {
    expect(changedFields({fhirServerBaseUrl: 'https://b', maxRetries: 2}, {fhirServerBaseUrl: URL, lagDuration: 'P1DT0H0M'}).sort()).toEqual([
      'fhirServerBaseUrl',
      'lagDuration',
      'maxRetries'
    ]);
  });

  it('is empty when nothing differs', () => {
    expect(changedFields({fhirServerBaseUrl: URL}, {fhirServerBaseUrl: URL})).toEqual([]);
  });
});

describe('recheckReason', () => {
  const passed = {valuesKey: 'a', url: URL, testedOn: '2026-12-18T09:00:00Z', success: true};

  it('is null without a passed test, or while the values still match it', () => {
    expect(recheckReason(null, 'b', URL)).toBeNull();
    expect(recheckReason({...passed, success: false}, 'b', URL)).toBeNull();
    expect(recheckReason(passed, 'a', URL)).toBeNull();
  });

  it('names the URL when it moved, and the settings otherwise', () => {
    expect(recheckReason(passed, 'b', 'https://other')).toBe(RECHECK.URL);
    expect(recheckReason(passed, 'b', URL)).toBe(RECHECK.SETTINGS);
    expect(recheckReason({...passed, url: undefined}, 'b', 'https://other')).toBe(RECHECK.SETTINGS);
  });
});
