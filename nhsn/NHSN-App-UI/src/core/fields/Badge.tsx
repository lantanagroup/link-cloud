import {Badge as CoreBadge} from '@nhsn/nhsn-react-core';
import type {IconType} from 'react-icons';
import {BADGE_TONE_CLASS, BADGE_TONE_VARIANT} from '../shared/appConstants';

export type BadgeTone = 'info' | 'success' | 'danger' | 'lock' | 'neutral' | 'flagged';

export interface BadgeProps {
  /** Already translated. */
  label: string;
  tone?: BadgeTone;
  icon?: IconType;
}



/** Wraps the package's `Badge`. That badge is `aria-hidden`, so the label is repeated for assistive technology. */
export function Badge({label, tone = 'info', icon: Icon}: BadgeProps) {
  return (
    <span className="nhsn-link__ds-core-badge">
      <CoreBadge
        variant={BADGE_TONE_VARIANT[tone]}
        shape="square"
        className={`nhsn-link__ds-badge ${BADGE_TONE_CLASS[tone]}`}>
        {Icon && <Icon size={12} aria-hidden="true" focusable="false" />}
        {label}
      </CoreBadge>
      <span className="nhsn-link__visually-hidden">{label}</span>
    </span>
  );
}
