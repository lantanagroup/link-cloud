import type {ReactNode} from 'react';
import {MessageContainer} from '@nhsn/nhsn-react-core';
import {Icon} from './Icon';
import type {IconName} from './icons';
import type {AlertTone} from '../shared/appConstants';
import {
  ALERT_TONE,
  ALERT_ASSERTIVE_TONES,
  ALERT_ICON_SIZE,
  ALERT_TONE_CLASS,
  ALERT_TONE_ICON,
  ALERT_TONE_TYPE
} from '../shared/appConstants';

export interface AlertProps {
  tone?: AlertTone;
  /** Already translated. */
  title: string;
  /** Already translated. */
  body?: ReactNode;
  /** Already translated, one per row, for example each value an upload could not apply. */
  items?: string[];
  /** Replaces the tone's icon. */
  icon?: IconName;
  details?: ReactNode;
  /** Action buttons under the text. */
  children?: ReactNode;
}

/**
 * The design's Alert on the package's `MessageContainer`. The container has no live-region
 * role and a Kendo font icon, so the role and icon are ours.
 */
export function Alert({tone = ALERT_TONE.INFO, title, body, items = [], icon, details, children}: AlertProps) {
  return (
    <div role={ALERT_ASSERTIVE_TONES.includes(tone) ? 'alert' : 'status'} className="nhsn-link__ds-alert-region">
      <MessageContainer type={ALERT_TONE_TYPE[tone]} className={`nhsn-link__ds-alert ${ALERT_TONE_CLASS[tone]}`}>
        <span className="nhsn-link__ds-alert-icon">
          <Icon name={icon ?? ALERT_TONE_ICON[tone]} size={ALERT_ICON_SIZE} />
        </span>
        <div className="nhsn-link__ds-alert-main">
          <span className="nhsn-link__ds-alert-title">{title}</span>
          {body && <span>{body}</span>}
          {items.length > 0 && (
            <ul className="nhsn-link__ds-alert-items">
              {items.map(item => (
                <li key={item}>{item}</li>
              ))}
            </ul>
          )}
          {details}
          {children && <div className="nhsn-link__ds-alert-actions">{children}</div>}
        </div>
      </MessageContainer>
    </div>
  );
}
