import type {ReactNode} from 'react';
import {MessageContainer} from '@nhsn/nhsn-react-core';
import type {IconType} from 'react-icons';
import {LuX} from 'react-icons/lu';
import {ALERT_TONE_CLASS, ALERT_TONE_ICON, ALERT_TONE_TYPE} from '../shared/appConstants';
import type {AlertTone} from '../shared/appConstants';

export type {AlertTone};

export type AlertDismiss =
  | {onDismiss?: undefined; dismissLabel?: undefined}
  | {onDismiss: () => void; dismissLabel: string};

export type AlertProps = AlertDismiss & {
  tone?: AlertTone;
  /** Already translated. */
  title: string;
  /** Already translated. */
  body?: ReactNode;
  /** Already translated, one per row, for example each value a worksheet upload could not apply. */
  items?: string[];
  /** Replaces the tone's icon; `null` shows none. */
  icon?: IconType | null;
  maxWidth?: string | number;
  /** Action buttons. */
  children?: ReactNode;
};

export function Alert({
  tone = 'success',
  title,
  body,
  items = [],
  icon,
  maxWidth = '760px',
  children,
  onDismiss,
  dismissLabel
}: AlertProps) {
  const Icon = icon === undefined ? ALERT_TONE_ICON[tone] : icon;

  return (
    <div role={tone === 'danger' || tone === 'warning' ? 'alert' : 'status'} className="nhsn-link__ds-core-message" style={{maxWidth}}>
      <MessageContainer type={ALERT_TONE_TYPE[tone]} className={`nhsn-link__ds-alert ${ALERT_TONE_CLASS[tone]}`}>
        {Icon && <Icon size={22} className="nhsn-link__ds-alert-icon" aria-hidden="true" focusable="false" />}
        <div className="nhsn-link__ds-alert-main">
          <span className="nhsn-link__ds-alert-title">{title}</span>
          {body && <span className="nhsn-link__ds-alert-body">{body}</span>}
          {items.length > 0 && (
            <ul className="nhsn-link__ds-alert-items">
              {items.map((item, index) => (
                <li key={`${index}:${item}`}>{item}</li>
              ))}
            </ul>
          )}
          {children && <div className="nhsn-link__ds-alert-actions">{children}</div>}
        </div>
        {onDismiss && (
          <button type="button" className="nhsn-link__ds-alert-dismiss" aria-label={dismissLabel} onClick={onDismiss}>
            <LuX size={18} aria-hidden="true" focusable="false" />
          </button>
        )}
      </MessageContainer>
    </div>
  );
}
