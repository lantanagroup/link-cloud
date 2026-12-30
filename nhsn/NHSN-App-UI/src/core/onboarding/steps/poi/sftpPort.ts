import {TASK_ERROR, type TaskErrors} from '../../tasks/taskCheck';
import {isDigits, POI_FIELD} from './constants';

export type PortDraft = string | undefined;

export function changeSftpPort(text: string): {port: number | undefined; draft: PortDraft} {
  const value = text.trim();
  if (value === '') {
    return {port: undefined, draft: undefined};
  }
  return isDigits(value) ? {port: Number(value), draft: undefined} : {port: undefined, draft: text};
}

export function sftpPortText(port: number | undefined, draft: PortDraft): string {
  return draft ?? (port === undefined ? '' : String(port));
}

export function sftpScreenErrors(draft: PortDraft): TaskErrors {
  return draft === undefined ? {} : {[POI_FIELD.SFTP_PORT]: TASK_ERROR.invalidFormat};
}
