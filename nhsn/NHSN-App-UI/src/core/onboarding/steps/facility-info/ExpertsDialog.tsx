import {useTranslation} from 'react-i18next';
import {Button, Dialog, Icon} from '../../../fields';
import {EXPERT_ICON, EXPERTS, ICON_NAME, NEW_BUTTON_VARIANT} from '../../../shared/appConstants';

const EXPERT_ICON_SIZE = 18;

export interface ExpertsDialogProps {
  open: boolean;
  onClose: () => void;
  onOpenHelp: () => void;
}

export function ExpertsDialog({open, onClose, onOpenHelp}: ExpertsDialogProps) {
  const {t} = useTranslation(['onboarding', 'common']);

  return (
    <Dialog
      open={open}
      title={t('facilityDetails.experts.title')}
      closeLabel={t('common:actions.close')}
      onClose={onClose}
      footer={
        <>
          <Button
            label={t('facilityDetails.experts.moreInHelp')}
            variant={NEW_BUTTON_VARIANT.TERTIARY}
            iconLeft={ICON_NAME.HELP}
            iconRight={null}
            onClick={onOpenHelp}
          />
          <Button label={t('facilityDetails.experts.gotIt')} variant={NEW_BUTTON_VARIANT.PRIMARY} iconLeft={ICON_NAME.CLOSE} iconRight={null} onClick={onClose} />
        </>
      }>
      <p>{t('facilityDetails.experts.intro')}</p>
      {EXPERTS.map(kind => (
        <div key={kind} className="nhsn-link__facility-expert">
          <Icon name={EXPERT_ICON[kind]} size={EXPERT_ICON_SIZE} />
          <span>
            <b>{t(`facilityDetails.experts.${kind}`)}</b>: {t(`facilityDetails.experts.${kind}Body`)}
          </span>
        </div>
      ))}
      <p>{t('facilityDetails.experts.outro')}</p>
    </Dialog>
  );
}
