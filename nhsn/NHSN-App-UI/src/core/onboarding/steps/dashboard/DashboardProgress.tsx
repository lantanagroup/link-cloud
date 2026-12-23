import {Trans, useTranslation} from 'react-i18next';
import type {TaskStatus} from '../../../fields';
import {PROGRESS_SEGMENT_CLASS} from './constants';

export interface DashboardProgressProps {
  /** Every task's state, in step order; one segment each. */
  statuses: Array<{id: string; status: TaskStatus}>;
  complete: number;
}

/** "8/9 tasks complete" above one segment per task, coloured by its state. */
export function DashboardProgress({statuses, complete}: DashboardProgressProps) {
  const {t} = useTranslation('onboarding');

  return (
    <div className="nhsn-link__dashboard-progress">
      <p className="nhsn-link__dashboard-progress-count">
        <Trans
          t={t}
          i18nKey="onboarding:dashboard.progress"
          values={{complete, total: statuses.length}}
          components={{number: <b />, total: <span className="nhsn-link__dashboard-progress-total" />}}
        />
      </p>
      <div className="nhsn-link__dashboard-segments" aria-hidden="true">
        {statuses.map(({id, status}) => (
          <i key={id} className={PROGRESS_SEGMENT_CLASS[status]} />
        ))}
      </div>
    </div>
  );
}
