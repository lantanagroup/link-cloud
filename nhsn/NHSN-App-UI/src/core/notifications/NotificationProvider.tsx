import React, {
    createContext,
    PropsWithChildren,
    useCallback,
    useContext,
    useEffect,
    useMemo,
    useRef,
    useState
} from 'react';
import {useTranslation} from 'react-i18next';
import {Toast} from '../fields/Toast';
import {NOTIFICATION_VARIANT_TONE} from '../shared/appConstants';

export type NotificationVariant = 'success' | 'error' | 'info';

export interface NotificationMessage {
  id: string;
  message: string;
  variant: NotificationVariant;
  autoDismiss: boolean;
  action?: NotificationAction;
}

export interface NotificationAction {
  label: string;
  onAction: () => void;
}

interface NotificationContextValue {
  notifySuccess: (message: string, action?: NotificationAction) => void;
  notifyError: (message: string) => void;
  notifyInfo: (message: string) => void;
  closeNotification: (id: string) => void;
  dismissActions: () => void;
}

const NotificationContext = createContext<NotificationContextValue | null>(null);

const TOAST_MS = 5000;
const ACTION_TOAST_MS = 20000;

export function NotificationProvider({ children }: PropsWithChildren) {
  const {t} = useTranslation('common');
  const [notifications, setNotifications] = useState<NotificationMessage[]>([]);
  const timers = useRef<Record<string, number>>({});

  const closeNotification = useCallback((id: string) => {
    if (timers.current[id]) {
      window.clearTimeout(timers.current[id]);
      delete timers.current[id];
    }

    setNotifications(current => current.filter(notification => notification.id !== id));
  }, []);

  useEffect(() => {
    return () => {
      Object.values(timers.current).forEach(timerId => window.clearTimeout(timerId));
      timers.current = {};
    };
  }, []);

  const dismissActions = useCallback(() => {
    setNotifications(current => current.filter(notification => !notification.action));
  }, []);

  const addNotification = useCallback((message: string, variant: NotificationVariant, autoDismiss: boolean, action?: NotificationAction) => {
    const id = crypto.randomUUID();
    const notification: NotificationMessage = { id, message, variant, autoDismiss, action };
    setNotifications(current => [...(action ? current.filter(other => !other.action) : current), notification]);

    if (autoDismiss) {
      timers.current[id] = window.setTimeout(() => {
        closeNotification(id);
      }, action ? ACTION_TOAST_MS : TOAST_MS);
    }
  }, [closeNotification]);

  const contextValue = useMemo<NotificationContextValue>(() => ({
    notifySuccess: (message: string, action?: NotificationAction) => addNotification(message, 'success', true, action),
    notifyError: (message: string) => addNotification(message, 'error', true),
    notifyInfo: (message: string) => addNotification(message, 'info', true),
    closeNotification,
    dismissActions
  }), [addNotification, closeNotification, dismissActions]);

  return (
    <NotificationContext.Provider value={contextValue}>
      {children}
      <div className="nhsn-link__toast-stack" aria-live="polite" aria-atomic="false">
        {notifications.map(notification => (
          <div key={notification.id} className="nhsn-link__toast-stack-item">
            <Toast
              message={notification.message}
              tone={NOTIFICATION_VARIANT_TONE[notification.variant]}
              onClose={() => closeNotification(notification.id)}
              announce={false}
              actionLabel={notification.action?.label}
              onAction={
                notification.action &&
                (() => {
                  closeNotification(notification.id);
                  notification.action?.onAction();
                })
              }
              dismissLabel={t('notifications.close')}
            />
          </div>
        ))}
      </div>
    </NotificationContext.Provider>
  );
}

export function useNotifications(): NotificationContextValue {
  const context = useContext(NotificationContext);
  if (!context) {
    throw new Error('useNotifications must be used within a NotificationProvider.');
  }

  return context;
}