import {describe, expect, it} from 'vitest';
import {validateFacility} from './validate';

describe('validateFacility', () => {
  it('reports the time zone as missing on an empty task, with no errors', () => {
    expect(validateFacility({})).toEqual({errors: {}, missing: ['timeZone']});
  });

  it('treats a blank time zone as missing', () => {
    expect(validateFacility({timeZone: '  ', reportingPlanAcknowledged: true}).missing).toEqual(['timeZone']);
  });

  it('does not need the plan to be approved', () => {
    expect(validateFacility({timeZone: 'America/Chicago', reportingPlanAcknowledged: false})).toEqual({errors: {}, missing: []});
  });

  it('is complete with a time zone', () => {
    expect(validateFacility({timeZone: 'America/Chicago'})).toEqual({errors: {}, missing: []});
  });
});
