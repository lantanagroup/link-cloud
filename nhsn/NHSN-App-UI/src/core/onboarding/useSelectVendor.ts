import {useMutation, useQuery, useQueryClient} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../api/ApiClientContext';
import type {EhrVendor, UserInfoResponse} from '../api/contracts';
import {useNotifications} from '../notifications/NotificationProvider';
import {ONBOARDING_TASKS_QUERY_KEY, QUERY_KEYS, VENDOR_CHANGE_QUERY_KEYS} from '../shared/appConstants';
import {useSaveStatus} from './SaveStatusContext';

export function useSelectVendor(onSaved?: () => void) {
  const {t} = useTranslation('onboarding');
  const api = useApiClient();
  const queryClient = useQueryClient();
  const {notifySuccess, notifyError} = useNotifications();
  const {markSaved} = useSaveStatus();

  const profiles = useQuery({
    queryKey: [QUERY_KEYS.VENDOR_PROFILES],
    queryFn: () => api.getVendorProfiles(),
    staleTime: Infinity
  });

  const select = useMutation({
    mutationFn: (vendor: EhrVendor) => api.selectVendor(vendor),
    onSuccess: (tasks, vendor) => {
      onSaved?.();
      queryClient.setQueryData(ONBOARDING_TASKS_QUERY_KEY, tasks);
      queryClient.setQueryData<UserInfoResponse>([QUERY_KEYS.USER_INFO], user => user && {...user, vendor});
      VENDOR_CHANGE_QUERY_KEYS.forEach(queryKey => void queryClient.invalidateQueries({queryKey}));
      void queryClient.invalidateQueries({queryKey: [QUERY_KEYS.USER_INFO]});
      markSaved();
      notifySuccess(t('ehrModal.saved', {ehr: vendor}));
    },
    onError: () => notifyError(t('ehrModal.saveFailed'))
  });

  return {profiles, select};
}
