import './HelpPanel.css';
import {useTranslation} from 'react-i18next';
import {Button, Dialog} from '../fields';
import {DIALOG_PLACEMENT, HELP_TABS, I18N_NS_ONBOARDING, NEW_BUTTON_SIZE, NEW_BUTTON_VARIANT} from '../shared/appConstants';
import {ExpertsView} from './ExpertsView';
import {FaqView} from './FaqView';
import {HELP_DEFAULT_TAB, HELP_TEXT, HELP_TICKET_VIEW} from './constants';
import {HelpTabs} from './HelpTabs';
import {TicketView} from './TicketView';
import type {HelpTarget, HelpView, SubmitTicket, TicketDraft} from './types';
import {WorksheetsView} from './WorksheetsView';

export interface HelpPanelProps {
  open: boolean;
  target: HelpTarget;
  onViewChange: (view: HelpView, focusView?: boolean) => void;
  ticketDraft: TicketDraft;
  onClose: () => void;
  onSubmitTicket?: SubmitTicket;
}

/** The Help panel: the shared side Dialog holding `HelpTabs`, one for each of `HELP_TABS`. */
export function HelpPanel({open, target, onViewChange, ticketDraft, onClose, onSubmitTicket}: HelpPanelProps) {
  const {t} = useTranslation([I18N_NS_ONBOARDING]);
  const {view, step, focusView} = target;
  const tabs = HELP_TABS.map(tab => ({id: tab, label: t(HELP_TEXT.tab(tab))}));
  const activeTab = view === HELP_TICKET_VIEW ? HELP_DEFAULT_TAB : view;

  function body() {
    switch (view) {
      case 'worksheets':
        return <WorksheetsView />;
      case 'experts':
        return <ExpertsView />;
      case HELP_TICKET_VIEW:
        return (
          <div className="nhsn-link__help-view">
            <div>
              <Button
                label={t(HELP_TEXT.ticketBack)}
                variant={NEW_BUTTON_VARIANT.TERTIARY}
                size={NEW_BUTTON_SIZE.SM}
                iconLeft="arrowLeft"
                iconRight={null}
                onClick={() => onViewChange(HELP_DEFAULT_TAB, true)}
              />
            </div>
            <TicketView draft={ticketDraft} onSubmit={onSubmitTicket} />
          </div>
        );
      default:
        return (
          <FaqView key={step} initialStep={step} focusHeading={focusView} onCreateTicket={() => onViewChange(HELP_TICKET_VIEW)} />
        );
    }
  }

  return (
    <Dialog
      open={open}
      title={t(HELP_TEXT.region)}
      closeLabel={t(HELP_TEXT.close)}
      placement={DIALOG_PLACEMENT.SIDE}
      onClose={onClose}>
      <HelpTabs ariaLabel={t(HELP_TEXT.region)} tabs={tabs} activeTab={activeTab} onTabChange={onViewChange}>
        {body()}
      </HelpTabs>
    </Dialog>
  );
}
