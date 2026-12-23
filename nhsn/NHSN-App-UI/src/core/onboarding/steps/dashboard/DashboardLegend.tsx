import {Button, Icon} from '../../../fields';
import type {IconName, TaskStatus} from '../../../fields';
import {BUTTON_KIND, ICON_NAME} from '../../../shared/appConstants';
import {LEGEND_EXPERT_ICON_SIZE, LEGEND_STATUS_ICON_SIZE} from './constants';

export interface DashboardLegendProps {
  /** Already translated. Names the expert list, for example "Recommended support". */
  expertsLabel: string;
  experts: Array<{id: string; icon: IconName; label: string}>;
  /** Already translated, for example "Learn more: How to identify and work with your experts"; names the ⓘ button. */
  learnMoreLabel: string;
  onLearnMore: () => void;
  /** Already translated. Names the status list, for example "Task status". */
  statusesLabel: string;
  statuses: Array<{status: TaskStatus; label: string}>;
}

/** Below the step cards, in one wrapping row: what each expert icon and each task-state mark means. */
export function DashboardLegend({expertsLabel, experts, learnMoreLabel, onLearnMore, statusesLabel, statuses}: DashboardLegendProps) {
  return (
    <div className="nhsn-link__dashboard-legend">
      <ul className="nhsn-link__dashboard-legend-list" aria-label={expertsLabel}>
        {experts.map(expert => (
          <li key={expert.id} className="nhsn-link__dashboard-legend-item">
            <span className="nhsn-link__dashboard-legend-icon nhsn-link__dashboard-legend-icon--expert">
              <Icon name={expert.icon} size={LEGEND_EXPERT_ICON_SIZE} />
            </span>
            {expert.label}
          </li>
        ))}
      </ul>
      <span className="nhsn-link__dashboard-legend-learn">
        <Button kind={BUTTON_KIND.ICON} icon={ICON_NAME.INFO} label={learnMoreLabel} onClick={onLearnMore} />
      </span>
      <ul className="nhsn-link__dashboard-legend-list" aria-label={statusesLabel}>
        {statuses.map(({status, label}) => (
          <li key={status} className="nhsn-link__dashboard-legend-item">
            <span className="nhsn-link__dashboard-legend-icon">
              <Icon status={status} size={LEGEND_STATUS_ICON_SIZE} />
            </span>
            {label}
          </li>
        ))}
      </ul>
    </div>
  );
}
