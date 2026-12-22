import {useTranslation} from 'react-i18next';
import {Button, Dialog, SupportIcon} from '../../../fields';
import type {SupportKind} from '../../../fields';
import {BUTTON_VARIANT} from '../../../shared/appConstants';

const EXPERT_ICON_SIZE = 18;
const EXPERT_KINDS: SupportKind[] = ['it', 'mapping', 'clinical'];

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
            variant={BUTTON_VARIANT.TERTIARY}
            iconLeft="help"
            iconRight={null}
            onClick={onOpenHelp}
          />
          <Button label={t('facilityDetails.experts.gotIt')} variant={BUTTON_VARIANT.PRIMARY} iconLeft="close" iconRight={null} onClick={onClose} />
        </>
      }>
      <p>{t('facilityDetails.experts.intro')}</p>
      {EXPERT_KINDS.map(kind => (
        <div key={kind} className="nhsn-link__facility-expert">
          <SupportIcon kind={kind} size={EXPERT_ICON_SIZE} />
          <span>
            <b>{t(`facilityDetails.experts.${kind}`)}</b>: {t(`facilityDetails.experts.${kind}Body`)}
          </span>
        </div>
      ))}
      <p>{t('facilityDetails.experts.outro')}</p>
    </Dialog>
  );
}
