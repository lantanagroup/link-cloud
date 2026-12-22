import {Button} from './Button';
import {Icon} from './Icon';
import type {ToastTone} from '../shared/appConstants';
import {BUTTON_KIND, TOAST_TONE, ICON_NAME, TOAST_ICON_SIZE, TOAST_TONE_ICON} from '../shared/appConstants';

export type ToastDismiss =
  | {onClose?: undefined; dismissLabel?: undefined}
  | {
      onClose: () => void;
      /** Already translated, for example "Dismiss". */
      dismissLabel: string;
    };

export type ToastProps = ToastDismiss & {
  /** Already translated. */
  message: string;
  tone?: ToastTone;
  /** Already translated, for example "Undo". */
  actionLabel?: string;
  onAction?: () => void;
  /** Set false when a parent live region already announces the toast. */
  announce?: boolean;
};

/** The design's dark toast. The stack and its placement belong to the notification provider. */
export function Toast({message, tone = TOAST_TONE.DEFAULT, actionLabel, onAction, announce = true, onClose, dismissLabel}: ToastProps) {
  return (
    <div
      role={announce ? 'status' : undefined}
      className="nhsn-link__ds-toast">
      <span className={tone === TOAST_TONE.SAVING ? 'nhsn-link__ds-toast-icon nhsn-link__ds-spin' : 'nhsn-link__ds-toast-icon'}>
        <Icon name={TOAST_TONE_ICON[tone]} size={TOAST_ICON_SIZE} />
      </span>
      <span className="nhsn-link__ds-toast-message">{message}</span>
      {actionLabel && onAction && (
        <button type="button" className="nhsn-link__ds-toast-action" onClick={onAction}>
          {actionLabel}
        </button>
      )}
      {onClose && <Button kind={BUTTON_KIND.ICON} icon={ICON_NAME.CLOSE} iconSize={TOAST_ICON_SIZE} label={dismissLabel} onClick={onClose} />}
    </div>
  );
}
