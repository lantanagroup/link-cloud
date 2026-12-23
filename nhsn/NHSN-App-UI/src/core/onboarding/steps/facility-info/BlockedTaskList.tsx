import {useTranslation} from 'react-i18next';
import {FACILITY_BLOCKED_TASKS} from './facilityInfo.constants';

/** The tasks that lock while Facility Details is incomplete, each with a "Blocked" tag. */
export function BlockedTaskList() {
  const {t} = useTranslation('onboarding');

  return (
    <ul className="nhsn-link__facility-implist">
      {FACILITY_BLOCKED_TASKS.map(task => (
        <li key={task}>
          <span className="nhsn-link__facility-imptag">{t('facilityDetails.editing.blockedTag')}</span>
          <span>
            <b>{t(`dashboard.tasks.${task}`)}</b>{' '}
            <span className="nhsn-link__facility-muted">{t('facilityDetails.editing.blockedReason')}</span>
          </span>
        </li>
      ))}
    </ul>
  );
}
