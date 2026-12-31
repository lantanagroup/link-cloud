import {useEffect, useRef} from 'react';
import {useTranslation} from 'react-i18next';
import {Alert, Button} from '../../fields';
import {ALERT_TONE, BUTTON_VARIANT} from '../../shared/appConstants';
import {AUTOSAVE_STATUS, AUTOSAVE_STATUS_LABEL_KEYS, isStuck} from './constants';
import type {TaskStuckAlertProps} from './types';
import './TaskFormLock.css';

export function TaskStuckAlert({kind, onReload}: TaskStuckAlertProps) {
  const {t} = useTranslation(['onboarding']);
  const container = useRef<HTMLDivElement>(null);
  const conflict = kind === AUTOSAVE_STATUS.conflict;

  // Locking the form drops focus from the field being edited.
  useEffect(() => {
    if (conflict) {
      container.current?.focus();
    }
  }, [conflict]);

  if (!isStuck(kind)) {
    return null;
  }
  return (
    <div ref={container} className="nhsn-link__task-stuck" tabIndex={-1} data-task-stuck>
      <Alert tone={ALERT_TONE.WARNING} title={t(AUTOSAVE_STATUS_LABEL_KEYS[kind])}>
        {conflict && <Button label={t('tasks.autosave.reload')} variant={BUTTON_VARIANT.SECONDARY} iconRight={null} onClick={onReload} />}
      </Alert>
    </div>
  );
}
