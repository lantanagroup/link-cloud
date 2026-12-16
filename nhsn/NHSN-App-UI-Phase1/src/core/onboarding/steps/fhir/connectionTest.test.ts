import {describe, expect, it} from 'vitest';
import {describeConnectionTest} from './connectionTest';

const COPY: Record<string, string> = {
  'onboarding:fhirServerInfo.messages.testSuccess': 'Connection test succeeded.',
  'onboarding:fhirServerInfo.messages.testFailure': 'Connection test failed.',
  'onboarding:fhirServerInfo.messages.invalidBaseUrl': 'Enter a valid URL.'
};

/** Stands in for i18next's `t`: known keys resolve, unknown ones fall back to `defaultValue`. */
const t = (key: string, options?: {defaultValue?: string}) => COPY[key] ?? options?.defaultValue ?? key;

describe('describeConnectionTest', () => {
  it('reports a failure with the reason the server gave', () => {
    const outcome = describeConnectionTest(
      {
        success: false,
        messageKey: 'fhirServerInfo.messages.testFailure',
        detail: 'Unable to connect to the provided FHIR server URL.\nerrorMessage: No such host is known.'
      },
      t
    );

    expect(outcome).toEqual({
      success: false,
      message: 'Connection test failed.',
      detail: 'Unable to connect to the provided FHIR server URL.\nerrorMessage: No such host is known.'
    });
  });

  it('uses the copy for the message key the server named', () => {
    const outcome = describeConnectionTest({success: false, messageKey: 'fhirServerInfo.messages.invalidBaseUrl'}, t);

    expect(outcome).toEqual({success: false, message: 'Enter a valid URL.', detail: undefined});
  });

  it('accepts a message key that already carries its namespace', () => {
    const outcome = describeConnectionTest(
      {success: false, messageKey: 'onboarding:fhirServerInfo.messages.invalidBaseUrl'},
      t
    );

    expect(outcome.message).toBe('Enter a valid URL.');
  });

  it.each(['fhirServerInfo.messages.notInThisBuild', '', '   '])(
    'falls back to the generic failure line for the message key "%s"',
    messageKey => {
      const outcome = describeConnectionTest({success: false, messageKey, detail: 'TLS handshake failed.'}, t);

      expect(outcome.message).toBe('Connection test failed.');
      expect(outcome.detail).toBe('TLS handshake failed.');
    }
  );

  // The BFF serializes an absent detail as null, which the contract's `detail?: string` does not say.
  it.each(['  ', null as unknown as string])('treats the detail %j as no detail', detail => {
    const outcome = describeConnectionTest(
      {success: false, messageKey: 'fhirServerInfo.messages.testFailure', detail},
      t
    );

    expect(outcome.detail).toBeUndefined();
  });

  it('reports a success without a detail, even when the server sent one', () => {
    const outcome = describeConnectionTest(
      {success: true, messageKey: 'fhirServerInfo.messages.testSuccess', detail: 'ignored'},
      t
    );

    expect(outcome).toEqual({success: true, message: 'Connection test succeeded.', detail: undefined});
  });
});
