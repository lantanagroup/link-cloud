import type {ConnectionResult} from '../../../api/contracts';

const SUCCESS_KEY = 'onboarding:fhirServerInfo.messages.testSuccess';
const FAILURE_KEY = 'onboarding:fhirServerInfo.messages.testFailure';

type Translate = (key: string, options?: {defaultValue?: string}) => string;

/** What the FHIR step shows for a finished connection test. */
export interface ConnectionTestOutcome {
  success: boolean;
  message: string;
  /** The reason the server gave for a failure, as it gave it. Never set on success. */
  detail?: string;
}

/**
 * Turns a connection-test answer into what the step shows.
 *
 * The message is the server's own `messageKey` wherever this client has copy for it, and the
 * generic pass/fail line otherwise - the server sends the key without a namespace, and may name
 * one this build does not carry. A failure also keeps the server's `detail`, which is the only
 * thing that tells a mistyped URL from an unreachable host, a TLS failure or a rejected credential.
 */
export function describeConnectionTest(result: ConnectionResult, t: Translate): ConnectionTestOutcome {
  const fallback = t(result.success ? SUCCESS_KEY : FAILURE_KEY);
  const key = result.messageKey?.trim();
  const message = key ? t(key.includes(':') ? key : `onboarding:${key}`, {defaultValue: fallback}) : fallback;
  const detail = result.success ? undefined : result.detail?.trim() || undefined;

  return {success: result.success, message, detail};
}
