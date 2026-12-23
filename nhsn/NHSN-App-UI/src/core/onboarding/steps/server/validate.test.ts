import {describe, expect, it} from 'vitest';
import type {ServerTaskValues} from '../../../api/contracts';
import {INSECURE_URL_CODE, SERVER_PAGE_URL_CODE, TASK_ERROR, isCheckComplete} from '../../tasks/taskCheck';
import {validateServer} from './validate';
import {SERVER_FIELD} from './constants';

const COMPLETE: ServerTaskValues = {
  fhirServerBaseUrl: 'https://fhir.example.org/R4',
  maxConcurrentRequests: 5
};

describe('validateServer', () => {
  it('accepts the required values alone', () => {
    expect(isCheckComplete(validateServer(COMPLETE))).toBe(true);
  });

  it('marks an empty task missing, with no errors', () => {
    const check = validateServer({});

    expect(check.errors).toEqual({});
    expect(check.missing).toEqual([SERVER_FIELD.URL, SERVER_FIELD.MAX_CONCURRENT]);
  });

  it('refuses a base URL that is not a real http(s) address', () => {
    const check = validateServer({...COMPLETE, fhirServerBaseUrl: 'ftp://fhir.example.org'});

    expect(check.errors).toEqual({[SERVER_FIELD.URL]: TASK_ERROR.invalidUrl});
  });

  it('asks for https:// in place of http://', () => {
    const check = validateServer({...COMPLETE, fhirServerBaseUrl: 'http://fhir.example.org/R4'});

    expect(check.errors).toEqual({[SERVER_FIELD.URL]: INSECURE_URL_CODE});
  });

  it.each(['https://fhir.example.org/R4/Patient', 'https://fhir.example.org/R4/metadata', 'https://fhir.example.org/R4?x=1'])(
    'refuses %j as a page inside the server',
    url => {
      expect(validateServer({...COMPLETE, fhirServerBaseUrl: url}).errors).toEqual({[SERVER_FIELD.URL]: SERVER_PAGE_URL_CODE});
    }
  );

  it('keeps the range of each count', () => {
    const check = validateServer({...COMPLETE, maxConcurrentRequests: 101, maxRetries: 11});

    expect(check.errors).toEqual({
      [SERVER_FIELD.MAX_CONCURRENT]: TASK_ERROR.outOfRange,
      [SERVER_FIELD.MAX_RETRIES]: TASK_ERROR.outOfRange
    });
  });

  it('treats one pull time as unfinished and two out of order as an error', () => {
    const alone = validateServer({...COMPLETE, minAcquisitionPullTime: '01:00'});
    expect(alone.errors).toEqual({});
    expect(alone.missing).toEqual([SERVER_FIELD.MAX_PULL]);

    const reversed = validateServer({...COMPLETE, minAcquisitionPullTime: '05:00', maxAcquisitionPullTime: '01:00'});
    expect(reversed.errors).toEqual({[SERVER_FIELD.MAX_PULL]: TASK_ERROR.pullTimeOrder});

    const badTime = validateServer({...COMPLETE, minAcquisitionPullTime: '25:00', maxAcquisitionPullTime: '05:00'});
    expect(badTime.errors).toEqual({[SERVER_FIELD.MIN_PULL]: TASK_ERROR.invalidTime});
  });

  it('checks the lag as a duration under 60 days', () => {
    expect(validateServer({...COMPLETE, lagDuration: 'P1DT2H30M'}).errors).toEqual({});
    expect(validateServer({...COMPLETE, lagDuration: 'soon'}).errors).toEqual({[SERVER_FIELD.LAG]: TASK_ERROR.invalidDuration});
    expect(validateServer({...COMPLETE, lagDuration: 'P60D'}).errors).toEqual({[SERVER_FIELD.LAG]: TASK_ERROR.outOfRange});
  });
});
