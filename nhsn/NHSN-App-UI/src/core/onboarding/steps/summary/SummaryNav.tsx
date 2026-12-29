import {useId} from 'react';
import {Button, Icon, type IconName, type TaskStatus} from '../../../fields';
import {BUTTON_KIND, ID_SEPARATOR} from '../../../shared/appConstants';
import {SUMMARY_ICON_SIZE} from './constants';

export interface SummaryNavItem {
  id: string;
  label: string;
  status?: TaskStatus;
  icon?: IconName;
}

export interface SummaryNavGroup {
  id: string;
  title: string;
  items: SummaryNavItem[];
}

export interface SummaryNavProps {
  ariaLabel: string;
  groups: SummaryNavGroup[];
  onSelect: (id: string) => void;
}

export function SummaryNav({ariaLabel, groups, onSelect}: SummaryNavProps) {
  const id = useId();

  return (
    <nav aria-label={ariaLabel} className="nhsn-link__summary-nav">
      {groups.map(group => (
        <div key={group.id}>
          <p id={`${id}${ID_SEPARATOR}${group.id}`} className="nhsn-link__summary-overline nhsn-link__summary-nav-heading">
            {group.title}
          </p>
          <ul className="nhsn-link__summary-nav-list" aria-labelledby={`${id}${ID_SEPARATOR}${group.id}`}>
            {group.items.map(item => (
              <li key={item.id}>
                <Button
                  kind={BUTTON_KIND.TASK}
                  className="nhsn-link__summary-nav-item"
                  label={item.label}
                  unavailable={false}
                  onClick={() => onSelect(item.id)}>
                  {item.status ? <Icon status={item.status} size={SUMMARY_ICON_SIZE} /> : item.icon && <Icon name={item.icon} size={SUMMARY_ICON_SIZE} />}
                  <span className="nhsn-link__truncate" title={item.label}>
                    {item.label}
                  </span>
                </Button>
              </li>
            ))}
          </ul>
        </div>
      ))}
    </nav>
  );
}
