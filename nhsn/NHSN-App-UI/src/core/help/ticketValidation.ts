import {EMAIL_PATTERN, TICKET_ERROR, TICKET_FIELD} from './constants';
import type {TicketErrors, TicketValues} from './types';

/** Field to i18n key under `onboarding:help.ticket.errors`. Empty values of optional fields give none. */
export function validateTicket(values: TicketValues): TicketErrors {
  const errors: TicketErrors = {};
  if (!values.name.trim()) {
    errors[TICKET_FIELD.NAME] = TICKET_ERROR.NAME;
  }
  const email = values.email.trim();
  if (!email) {
    errors[TICKET_FIELD.EMAIL] = TICKET_ERROR.EMAIL_REQUIRED;
  } else if (!EMAIL_PATTERN.test(email)) {
    errors[TICKET_FIELD.EMAIL] = TICKET_ERROR.EMAIL_INVALID;
  }
  if (!values.subject.trim()) {
    errors[TICKET_FIELD.SUBJECT] = TICKET_ERROR.SUBJECT;
  }
  if (!values.description.trim()) {
    errors[TICKET_FIELD.DESCRIPTION] = TICKET_ERROR.DESCRIPTION;
  }
  return errors;
}
