import {useTranslation} from 'react-i18next';
import {useNotifications} from '../notifications/NotificationProvider';
import {routeForTask} from '../routing/routes';
import {useRouter} from '../routing/RouterProvider';
import type {TaskId} from './taskSteps';

export function useOpenTask(): (task: TaskId) => void {
  const {t} = useTranslation('onboarding');
  const {navigate} = useRouter();
  const {notifyInfo} = useNotifications();

  return (task: TaskId) => {
    const route = routeForTask(task);
    if (route) {
      void navigate({to: {id: route}});
    } else {
      notifyInfo(t('dashboard.notAvailableYet'));
    }
  };
}
