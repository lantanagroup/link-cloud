import {useEffect, useRef, useState} from 'react';
import type {IconType} from 'react-icons';
import {LuX} from 'react-icons/lu';
import {TOAST_TONE_ICON} from '../shared/appConstants';

export type ToastTone = 'default' | 'danger' | 'info' | 'saving';

export type ToastDismiss =
  | {onClose?: undefined; dismissible?: undefined; dismissLabel?: undefined}
  | {onClose: () => void; dismissible: false; dismissLabel?: undefined}
  | {onClose: () => void; dismissible?: true; dismissLabel: string};

export type ToastProps = ToastDismiss & {
  /** Already translated. */
  message: string;
  tone?: ToastTone;
  /** Replaces the tone's icon; `null` shows none. */
  icon?: IconType | null;
  /** Already translated. */
  actionLabel?: string;
  onAction?: () => void;
  /** Fixes the toast to the bottom centre of the viewport. */
  floating?: boolean;
  open?: boolean;
  /** Milliseconds before `onClose` is called; 0 or omitted never auto-closes. Hover and focus pause it. */
  duration?: number;
  /** Changing it restarts the timer for an identical message shown again. */
  stamp?: number | string;
  /** Set false when a parent live region already announces the toast. */
  announce?: boolean;
};


export function Toast({
  message,
  tone = 'default',
  icon,
  actionLabel,
  onAction,
  floating = false,
  open = true,
  duration = 0,
  stamp,
  announce = true,
  onClose,
  dismissible,
  dismissLabel
}: ToastProps) {
  const [paused, setPaused] = useState(false);
  const onCloseRef = useRef(onClose);
  onCloseRef.current = onClose;
  const hasClose = Boolean(onClose);

  useEffect(() => {
    if (!open || paused || duration <= 0 || !hasClose) {
      return;
    }
    const timer = window.setTimeout(() => onCloseRef.current?.(), duration);
    return () => window.clearTimeout(timer);
  }, [open, paused, duration, hasClose, message, stamp]);

  if (!open) {
    return null;
  }

  const Icon = icon === undefined ? TOAST_TONE_ICON[tone] : icon;

  return (
    <div
      role={announce ? 'status' : undefined}
      aria-live={announce ? 'polite' : undefined}
      className={`nhsn-link__ds-toast${floating ? ' nhsn-link__ds-toast--floating' : ''}`}
      onMouseEnter={() => setPaused(true)}
      onMouseLeave={() => setPaused(false)}
      onFocus={() => setPaused(true)}
      onBlur={() => setPaused(false)}>
      {Icon && (
        <Icon
          size={18}
          className="nhsn-link__ds-toast-icon"
          aria-hidden="true"
          focusable="false"
        />
      )}
      <span>{message}</span>
      {actionLabel && (
        <button type="button" className="nhsn-link__ds-toast-action" onClick={() => onAction?.()}>
          {actionLabel}
        </button>
      )}
      {hasClose && dismissible !== false && (
        <button type="button" className="nhsn-link__ds-toast-dismiss" aria-label={dismissLabel} onClick={onClose}>
          <LuX size={16} aria-hidden="true" focusable="false" />
        </button>
      )}
    </div>
  );
}
