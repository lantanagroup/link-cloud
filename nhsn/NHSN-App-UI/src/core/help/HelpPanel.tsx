import './HelpPanel.css';
import {useTranslation} from 'react-i18next';
import {LuArrowLeft} from 'react-icons/lu';
import {Button, Dialog, Drawer} from '../fields';
import {BUTTON_SIZE, BUTTON_VARIANT, DIALOG_PLACEMENT, HELP_TABS, I18N_NS_ONBOARDING} from '../shared/appConstants';
import {ExpertsView} from './ExpertsView';
import {FaqView} from './FaqView';
import {HELP_DEFAULT_TAB, HELP_DRAWER_HEIGHT, HELP_TEXT, HELP_TICKET_VIEW} from './constants';
import {TicketView} from './TicketView';
import type {HelpTarget, HelpView, SubmitTicket} from './types';
import {WorksheetsView} from './WorksheetsView';

export interface HelpPanelProps {
  open: boolean;
  target: HelpTarget;
  onViewChange: (view: HelpView) => void;
  onClose: () => void;
  onSubmitTicket?: SubmitTicket;
}

/** The Help panel: the shared side Dialog holding the shared Drawer, whose tabs are `HELP_TABS`. */
export function HelpPanel({open, target, onViewChange, onClose, onSubmitTicket}: HelpPanelProps) {
  const {t} = useTranslation([I18N_NS_ONBOARDING]);
  const {view, step} = target;
  const tabs = HELP_TABS.map(tab => t(HELP_TEXT.tab(tab)));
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
                variant={BUTTON_VARIANT.TERTIARY}
                size={BUTTON_SIZE.SM}
                iconLeft={LuArrowLeft}
                iconRight={null}
                onClick={() => onViewChange(HELP_DEFAULT_TAB)}
              />
            </div>
            <TicketView onSubmit={onSubmitTicket} />
          </div>
        );
      default:
        return <FaqView key={step} initialStep={step} onCreateTicket={() => onViewChange(HELP_TICKET_VIEW)} />;
    }
  }

  return (
    <Dialog
      open={open}
      title={t(HELP_TEXT.region)}
      closeLabel={t(HELP_TEXT.close)}
      placement={DIALOG_PLACEMENT.SIDE}
      onClose={onClose}>
      <Drawer
        inline
        height={HELP_DRAWER_HEIGHT}
        ariaLabel={t(HELP_TEXT.region)}
        tabs={tabs}
        activeTab={tabs[HELP_TABS.indexOf(activeTab)]}
        onTabChange={label => onViewChange(HELP_TABS[tabs.indexOf(label)] ?? HELP_DEFAULT_TAB)}>
        {body()}
      </Drawer>
    </Dialog>
  );
}
