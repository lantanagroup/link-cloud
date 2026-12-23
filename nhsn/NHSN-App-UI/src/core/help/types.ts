import type {Dispatch, SetStateAction} from 'react';
import type {HelpTab} from '../shared/types';
import type {HELP_TICKET_VIEW, TICKET_FIELD} from './constants';

/** What the panel shows: one of the tabs, or the ticket form. */
export type HelpView = HelpTab | typeof HELP_TICKET_VIEW;

export interface HelpTarget {
  view: HelpView;
  /** Onboarding step whose resources open first on the FAQs tab. */
  step?: number;
  /** Set when a button that removes itself changed the view, so the new view takes keyboard focus. */
  focusView?: boolean;
}

export interface HelpContextValue {
  open: (target?: Partial<HelpTarget>) => void;
  close: () => void;
}

export type TicketCategory = 'technical' | 'question' | 'plan' | 'accuracy' | 'other';
export type TicketField = (typeof TICKET_FIELD)[keyof typeof TICKET_FIELD];

export interface TicketValues {
  name: string;
  email: string;
  task: string;
  category: TicketCategory;
  subject: string;
  description: string;
}

/** What the host hands over when a ticket is submitted; the panel itself sends nothing. */
export type SubmitTicket = (values: TicketValues) => Promise<{number: string}>;

/** The ticket being written. It lives above the form so that leaving the view does not lose it. */
export interface TicketDraft {
  values?: TicketValues;
  setValues: Dispatch<SetStateAction<TicketValues | undefined>>;
  sending: boolean;
  setSending: Dispatch<SetStateAction<boolean>>;
}

export type TicketErrors = Partial<Record<TicketField, string>>;
