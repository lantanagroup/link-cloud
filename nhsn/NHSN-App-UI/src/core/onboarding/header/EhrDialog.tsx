import {useMutation, useQuery, useQueryClient} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../api/ApiClientContext';
import type {EhrVendor} from '../../api/contracts';
import {Alert, Button, Dialog, NHSNLoadingIndicator, RadioGroup, Toast} from '../../fields';
import {useNotifications} from '../../notifications/NotificationProvider';
import {
  ALERT_TONE,
  BUTTON_VARIANT,
  ONBOARDING_TASKS_QUERY_KEY,
  QUERY_KEYS,
  RADIO_GROUP_VARIANT,
  TOAST_TONE,
  VENDOR_CHANGE_QUERY_KEYS
} from '../../shared/appConstants';
import {useSaveStatus} from '../SaveStatusContext';

export interface EhrDialogProps {
  current: EhrVendor;
  onClose: () => void;
}

export function EhrDialog({current, onClose}: EhrDialogProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const api = useApiClient();
  const queryClient = useQueryClient();
  const {notifySuccess, notifyError} = useNotifications();
  const {markSaved} = useSaveStatus();

  const profiles = useQuery({
    queryKey: [QUERY_KEYS.VENDOR_PROFILES],
    queryFn: () => api.getVendorProfiles(),
    staleTime: Infinity
  });

  const change = useMutation({
    mutationFn: (vendor: EhrVendor) => api.selectVendor(vendor),
    onSuccess: (tasks, vendor) => {
      onClose();
      queryClient.setQueryData(ONBOARDING_TASKS_QUERY_KEY, tasks);
      VENDOR_CHANGE_QUERY_KEYS.forEach(queryKey => void queryClient.invalidateQueries({queryKey}));
      void queryClient.invalidateQueries({queryKey: [QUERY_KEYS.USER_INFO]});
      markSaved();
      notifySuccess(t('ehrModal.saved', {ehr: vendor}));
    },
    onError: () => notifyError(t('ehrModal.saveFailed'))
  });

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
        value={(change.isPending && change.variables) || current}
        disabled={change.isPending}
        options={profiles.data.map(profile => ({
          value: profile.vendor,
          label: profile.displayName,
          description: t('ehrModal.optionDescription', {ehr: profile.displayName})
        }))}
        onChange={value => {
          const picked = profiles.data.find(profile => profile.vendor === value);
          if (picked) {
            change.mutate(picked.vendor);
          }
        }}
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
        footer={<Button variant={BUTTON_VARIANT.TERTIARY} iconRight={null} label={t('common:actions.cancel')} onClick={onClose} />}>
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
