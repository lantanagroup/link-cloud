import {useTranslation} from 'react-i18next';
import {Button, Dialog, Icon} from '../../fields';
import {ICON_NAME, BUTTON_VARIANT} from '../../shared/appConstants';
import {EXPERT_ICON_SIZE, EXPERT_ROLES} from './constants';
import type {ExpertsDialogProps} from './types';
import './ExpertsDialog.css';

export function ExpertsDialog({open, onClose, onMoreInHelp}: ExpertsDialogProps) {
  const {t} = useTranslation(['onboarding', 'common']);

  return (
    <Dialog
      open={open}
      title={t('tasks.experts.title')}
      closeLabel={t('common:actions.close')}
      onClose={onClose}
      footer={
        <>
          <Button
            variant={BUTTON_VARIANT.TERTIARY}
            iconLeft={ICON_NAME.HELP}
            iconRight={null}
            label={t('tasks.experts.moreInHelp')}
            onClick={() => onMoreInHelp?.()}
          />
          <Button iconRight={null} label={t('tasks.experts.gotIt')} onClick={onClose} />
        </>
      }>
      <div className="nhsn-link__experts">
        <p>{t('tasks.experts.intro')}</p>
        {EXPERT_ROLES.map(role => (
          <p key={role.key} className="nhsn-link__experts-role">
            <span className="nhsn-link__experts-icon">
              <Icon name={role.icon} size={EXPERT_ICON_SIZE} />
            </span>
            <span>
              <strong>{t(`tasks.experts.${role.key}.name`)}</strong>: {t(`tasks.experts.${role.key}.work`)}
            </span>
          </p>
        ))}
        <p>{t('tasks.experts.outro')}</p>
      </div>
    </Dialog>
  );
}
