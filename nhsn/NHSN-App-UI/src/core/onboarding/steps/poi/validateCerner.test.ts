import {describe, expect, it} from 'vitest';
import type {PoiTaskValues} from '../../../api/contracts';
import {MAX_TASK_TEXT_LENGTH} from '../../tasks/rules';
import {TASK_ERROR, isCheckComplete} from '../../tasks/taskCheck';
import {POI_FIELD} from './constants';
import {poiErrorKey} from './errorMessage';
import {validatePoi} from './validate';

const CERNER: PoiTaskValues = {
  vendor: 'Cerner',
  sftpHost: 'files.example.org',
  sftpPort: 22,
  sftpRemoteDirectory: '/census',
  acquisitionFrequency: 'PT1H0M'
};

describe('validatePoi for Cerner', () => {
  it('is complete with a host, a port and a frequency', () => {
    expect(isCheckComplete(validatePoi(CERNER))).toBe(true);
  });

  it('does not ask for the Epic list ids', () => {
    expect(validatePoi(CERNER).missing).toEqual([]);
  });

  it('asks for the host and the port when they are empty', () => {
    const check = validatePoi({...CERNER, sftpHost: ' ', sftpPort: undefined});

    expect(check.missing).toEqual(expect.arrayContaining([POI_FIELD.SFTP_HOST, POI_FIELD.SFTP_PORT]));
    expect(check.errors).toEqual({});
  });

  it.each(['sftp://files.example.org', 'files.example.org/census', 'files example'])('refuses the host %s', host => {
    expect(validatePoi({...CERNER, sftpHost: host}).errors[POI_FIELD.SFTP_HOST]).toBe(TASK_ERROR.invalidFormat);
  });

  it('accepts a bare host name and an IPv4 address', () => {
    expect(validatePoi({...CERNER, sftpHost: 'sftp'}).errors).toEqual({});
    expect(validatePoi({...CERNER, sftpHost: '10.0.0.5'}).errors).toEqual({});
  });

  it('refuses a host that is too long', () => {
    expect(validatePoi({...CERNER, sftpHost: 'a'.repeat(MAX_TASK_TEXT_LENGTH + 1)}).errors[POI_FIELD.SFTP_HOST]).toBe(TASK_ERROR.tooLong);
  });

  it.each([0, 65536])('refuses the port %s', port => {
    expect(validatePoi({...CERNER, sftpPort: port}).errors[POI_FIELD.SFTP_PORT]).toBe(TASK_ERROR.outOfRange);
  });

  it('treats a blank directory as the top level, and refuses one that is not absolute', () => {
    expect(isCheckComplete(validatePoi({...CERNER, sftpRemoteDirectory: ' '}))).toBe(true);
    expect(validatePoi({...CERNER, sftpRemoteDirectory: 'census'}).errors[POI_FIELD.SFTP_DIRECTORY]).toBe(TASK_ERROR.invalidFormat);
  });

  it('checks the frequency the same way as for Epic', () => {
    expect(validatePoi({...CERNER, acquisitionFrequency: 'PT0H4M'}).errors[POI_FIELD.FREQUENCY]).toBe(TASK_ERROR.outOfRange);
  });
});

describe('poiErrorKey for the SFTP fields', () => {
  it.each([
    [POI_FIELD.SFTP_HOST, 'required', 'poi.errors.hostRequired'],
    [POI_FIELD.SFTP_HOST, TASK_ERROR.invalidFormat, 'poi.errors.hostInvalid'],
    [POI_FIELD.SFTP_HOST, TASK_ERROR.tooLong, 'poi.errors.hostTooLong'],
    [POI_FIELD.SFTP_PORT, 'required', 'poi.errors.portRequired'],
    [POI_FIELD.SFTP_PORT, TASK_ERROR.invalidFormat, 'poi.errors.portInvalid'],
    [POI_FIELD.SFTP_PORT, TASK_ERROR.outOfRange, 'poi.errors.portRange'],
    [POI_FIELD.SFTP_DIRECTORY, TASK_ERROR.invalidFormat, 'poi.errors.directoryInvalid'],
    [POI_FIELD.SFTP_DIRECTORY, TASK_ERROR.tooLong, 'poi.errors.directoryTooLong']
  ])('words %s %s', (path, code, key) => {
    expect(poiErrorKey(path, code)).toBe(key);
  });
});
