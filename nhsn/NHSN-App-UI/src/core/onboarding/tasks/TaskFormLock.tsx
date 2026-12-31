import {useTranslation} from 'react-i18next';
import {TASK_STUCK_SELECTOR} from './constants';
import type {TaskFormLockProps} from './types';
import './TaskFormLock.css';

/** A click on the locked content takes the user to `TaskStuckAlert`; only one is on screen at a time. */
export function TaskFormLock({locked, children}: TaskFormLockProps) {
  const {t} = useTranslation(['onboarding']);
  const showAlert = () => {
    const alert = document.querySelector<HTMLElement>(TASK_STUCK_SELECTOR);
    alert?.scrollIntoView?.({block: 'nearest'});
    alert?.focus({preventScroll: true});
  };

  return (
    <div
      className={locked ? 'nhsn-link__task-lock nhsn-link__task-lock--locked' : 'nhsn-link__task-lock'}
      title={locked ? t('tasks.autosave.locked') : undefined}
      onClick={locked ? showAlert : undefined}>
      {/* Spread because React 18 has no typed `inert`. */}
      <div className="nhsn-link__task-lock-body" {...(locked ? {inert: ''} : {})}>
        {children}
      </div>
    </div>
  );
}
