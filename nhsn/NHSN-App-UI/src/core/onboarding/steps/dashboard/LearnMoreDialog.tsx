import {useTranslation} from 'react-i18next';
import {Button, Dialog} from '../../../fields';
import {ExpertList} from '../../../help';
import {ICON_NAME, NEW_BUTTON_VARIANT} from '../../../shared/appConstants';
import {LEARN_CONTENT} from './constants';
import type {LearnTopic} from './types';

export interface LearnMoreDialogProps {
  /** The topic to explain; null keeps the dialog closed. */
  topic: LearnTopic | null;
  onClose: () => void;
  /** Leaves this dialog for the Help panel. */
  onMoreHelp: () => void;
}

/** What an ⓘ button opens: a short explanation of its topic, with a way on to the Help panel. */
export function LearnMoreDialog({topic, onClose, onMoreHelp}: LearnMoreDialogProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  if (!topic) {
    return null;
  }
  const content = LEARN_CONTENT[topic];

  return (
    <Dialog
      open
      title={t(content.title)}
      closeLabel={t('common:actions.close')}
      onClose={onClose}
      footer={
        <>
          <Button
            variant={NEW_BUTTON_VARIANT.TERTIARY}
            iconLeft={ICON_NAME.HELP}
            iconRight={null}
            label={t('dashboard.learn.moreHelp')}
            onClick={onMoreHelp}
          />
          <Button iconRight={null} label={t('dashboard.learn.gotIt')} onClick={onClose} />
        </>
      }>
      <div className="nhsn-link__dashboard-learn">
        {content.before.map(key => (
          <p key={key}>{t(key)}</p>
        ))}
        {content.experts && <ExpertList />}
        {content.after.map(key => (
          <p key={key}>{t(key)}</p>
        ))}
      </div>
    </Dialog>
  );
}
