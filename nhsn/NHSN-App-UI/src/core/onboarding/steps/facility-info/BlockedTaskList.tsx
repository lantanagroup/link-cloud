import {useTranslation} from 'react-i18next';
import {Chip} from '../../../fields';
import {CHIP_TONE} from '../../../shared/appConstants';
import {FACILITY_BLOCKED_TASKS} from './facilityInfo.constants';

/** The tasks that lock while Facility Details is incomplete, each with a "Blocked" tag. */
export function BlockedTaskList() {
  const {t} = useTranslation('onboarding');

  return (
    <ul className="nhsn-link__facility-implist">
      {FACILITY_BLOCKED_TASKS.map(task => (
        <li key={task}>
          <Chip tone={CHIP_TONE.LOCKED} label={t('facilityDetails.editing.blockedTag')} />
          <span>
            <b>{t(`dashboard.tasks.${task}`)}</b>{' '}
            <span className="nhsn-link__facility-muted">{t('facilityDetails.editing.blockedReason')}</span>
          </span>
        </li>
      ))}
    </ul>
  );
}
