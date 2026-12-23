import {useMemo, useState} from 'react';
import type {ReactNode} from 'react';
import {HELP_DEFAULT_TAB} from './constants';
import {HelpContext} from './HelpContext';
import {HelpPanel} from './HelpPanel';
import type {HelpContextValue, HelpTarget, SubmitTicket, TicketValues} from './types';

export interface HelpProviderProps {
  /** Sends a ticket; omitted until the ServiceNow connection exists. */
  onSubmitTicket?: SubmitTicket;
  children: ReactNode;
}

const DEFAULT_TARGET: HelpTarget = {view: HELP_DEFAULT_TAB};

/** Owns whether the Help panel is open and what it shows. Renders it inline, inside the component's own subtree. */
export function HelpProvider({onSubmitTicket, children}: HelpProviderProps) {
  const [open, setOpen] = useState(false);
  const [target, setTarget] = useState<HelpTarget>(DEFAULT_TARGET);
  const [ticketValues, setTicketValues] = useState<TicketValues>();
  const [ticketSending, setTicketSending] = useState(false);

  const value = useMemo<HelpContextValue>(
    () => ({
      open: next => {
        setTarget({...DEFAULT_TARGET, ...next});
        setOpen(true);
      },
      close: () => {
        setOpen(false);
        setTarget(current => ({...current, focusView: undefined}));
      }
    }),
    []
  );

  return (
    <HelpContext.Provider value={value}>
      {children}
      <HelpPanel
        open={open}
        target={target}
        onViewChange={(view, focusView) => setTarget(current => ({...current, view, focusView}))}
        ticketDraft={{values: ticketValues, setValues: setTicketValues, sending: ticketSending, setSending: setTicketSending}}
        onClose={value.close}
        onSubmitTicket={onSubmitTicket}
      />
    </HelpContext.Provider>
  );
}
