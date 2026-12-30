import {describe, expect, it} from 'vitest';
import {TASK_ERROR} from '../../tasks/taskCheck';
import {POI_FIELD} from './constants';
import {changeSftpPort, sftpPortText, sftpScreenErrors} from './sftpPort';

describe('changeSftpPort', () => {
  it('turns digits into the port and clears the draft', () => {
    expect(changeSftpPort('2222')).toEqual({port: 2222, draft: undefined});
    expect(changeSftpPort(' 22 ')).toEqual({port: 22, draft: undefined});
  });

  it('turns an empty box into no port and no draft', () => {
    expect(changeSftpPort('')).toEqual({port: undefined, draft: undefined});
    expect(changeSftpPort('  ')).toEqual({port: undefined, draft: undefined});
  });

  it.each(['22a', '-1', '2.5', 'abc'])('keeps %s as a draft, since it is not a whole number', text => {
    expect(changeSftpPort(text)).toEqual({port: undefined, draft: text});
  });
});

describe('sftpPortText', () => {
  it('shows the draft while there is one, else the saved port, else nothing', () => {
    expect(sftpPortText(22, 'abc')).toBe('abc');
    expect(sftpPortText(22, undefined)).toBe('22');
    expect(sftpPortText(undefined, undefined)).toBe('');
  });
});

describe('sftpScreenErrors', () => {
  it('blocks saving only while the box holds something that is not a number', () => {
    expect(sftpScreenErrors('abc')).toEqual({[POI_FIELD.SFTP_PORT]: TASK_ERROR.invalidFormat});
    expect(sftpScreenErrors(undefined)).toEqual({});
  });
});
