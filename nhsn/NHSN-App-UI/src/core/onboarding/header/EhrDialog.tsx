import {useState} from 'react';
import {useTranslation} from 'react-i18next';
import type {EhrVendor} from '../../api/contracts';
import {Alert, Button, Dialog, NHSNLoadingIndicator, RadioGroup, Toast} from '../../fields';
import {ALERT_TONE, BUTTON_VARIANT, ICON_NAME, RADIO_GROUP_VARIANT, TOAST_TONE} from '../../shared/appConstants';
import {useSelectVendor} from '../useSelectVendor';

export interface EhrDialogProps {
  current: EhrVendor;
  onClose: () => void;
}

export function EhrDialog({current, onClose}: EhrDialogProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {profiles, select: change} = useSelectVendor(onClose);
  const [picked, setPicked] = useState<EhrVendor>(current);

  const options = () => {
    if (profiles.isError) {
      return <Alert tone={ALERT_TONE.DANGER} title={t('ehrModal.loadFailed')} />;
    }
    if (!profiles.data) {
      return (
        <div aria-busy="true">
          <NHSNLoadingIndicator />
          <p className="nhsn-link__visually-hidden" role="status">
            {t('ehrModal.loading')}
          </p>
        </div>
      );
    }
    return (
      <RadioGroup
        legend={t('ehrModal.optionsLegend')}
        variant={RADIO_GROUP_VARIANT.CARDS}
        value={picked}
        disabled={change.isPending}
        options={profiles.data.map(profile => ({
          value: profile.vendor,
          label: profile.displayName,
          icon: ICON_NAME.DATABASE,
          description: t('ehrModal.optionDescription', {ehr: profile.displayName})
        }))}
        onChange={value => setPicked(profiles.data.find(profile => profile.vendor === value)?.vendor ?? current)}
      />
    );
  };

  return (
    <>
      <Dialog
        open
        title={t('ehrModal.changeTitle')}
        closeLabel={t('common:actions.close')}
        onClose={onClose}
        footer={
          <>
            <Button variant={BUTTON_VARIANT.TERTIARY} iconRight={null} label={t('common:actions.cancel')} onClick={onClose} />
            <Button
              iconRight={null}
              label={t('ehrModal.confirm')}
              disabled={picked === current || change.isPending}
              onClick={() => change.mutate(picked)}
            />
          </>
        }>
        <p className="nhsn-link__onboarding-header-text">{t('ehrModal.changeBody')}</p>
        <p className="nhsn-link__onboarding-header-note">{t('ehrModal.changeRecheck')}</p>
        {options()}
        <p className="nhsn-link__visually-hidden" role="status">
          {change.isPending ? t('ehrModal.saving', {ehr: change.variables}) : ''}
        </p>
      </Dialog>
      {change.isPending && (
        <div className="nhsn-link__toast-stack nhsn-link__toast-stack--fixed">
          <div className="nhsn-link__toast-stack-item">
            <Toast tone={TOAST_TONE.SAVING} message={t('ehrModal.saving', {ehr: change.variables})} announce={false} />
          </div>
        </div>
      )}
    </>
  );
}
