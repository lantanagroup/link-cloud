import {describe, expect, it} from 'vitest';
import {validateTicket} from './ticketValidation';
import type {TicketValues} from './types';

const valid: TicketValues = {
  name: 'Pat Doe',
  email: 'pat@facility.org',
  task: 'general',
  category: 'question',
  subject: 'Connection test fails',
  description: 'The test returns 401.'
};

describe('validateTicket', () => {
  it('accepts a complete ticket', () => {
    expect(validateTicket(valid)).toEqual({});
  });

  it('asks for every required field when empty', () => {
    expect(validateTicket({...valid, name: '', email: '', subject: '', description: ''})).toEqual({
      name: 'name',
      email: 'emailRequired',
      subject: 'subject',
      description: 'description'
    });
  });

  it('treats whitespace as empty', () => {
    expect(validateTicket({...valid, name: '  ', subject: '\n'})).toEqual({name: 'name', subject: 'subject'});
  });

  it.each(['pat', 'pat@', 'pat@facility', 'pat @facility.org'])('rejects the email %s', email => {
    expect(validateTicket({...valid, email})).toEqual({email: 'emailInvalid'});
  });

  it('trims the email before checking it', () => {
    expect(validateTicket({...valid, email: ' pat@facility.org '})).toEqual({});
  });
});
