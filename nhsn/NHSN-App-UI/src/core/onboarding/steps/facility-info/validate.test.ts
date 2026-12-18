import {describe, expect, it} from 'vitest';
import {validateFacility} from './validate';

describe('validateFacility', () => {
  it('reports both required values as missing on an empty task, with no errors', () => {
    expect(validateFacility({})).toEqual({errors: {}, missing: ['timeZone', 'reportingPlanAcknowledged']});
  });

  it('treats a blank time zone as missing', () => {
    expect(validateFacility({timeZone: '  ', reportingPlanAcknowledged: true}).missing).toEqual(['timeZone']);
  });

  it('needs the acknowledgement to be true', () => {
    expect(validateFacility({timeZone: 'America/Chicago', reportingPlanAcknowledged: false}).missing).toEqual([
      'reportingPlanAcknowledged'
    ]);
  });

  it('is complete with a time zone and the acknowledgement', () => {
    expect(validateFacility({timeZone: 'America/Chicago', reportingPlanAcknowledged: true})).toEqual({errors: {}, missing: []});
  });
});
