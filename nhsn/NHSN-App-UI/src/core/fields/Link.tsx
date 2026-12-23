import {Icon} from './Icon';
import type {LinkVariant} from '../shared/appConstants';
import {ARIA_HAS_POPUP, FINISH_ICON_SIZE, ICON_NAME, LINK_ICON_SIZE, LINK_VARIANT} from '../shared/appConstants';

export interface LinkProps {
  /** Already translated. */
  label: string;
  /** Already translated. A fuller accessible name, when the label alone does not say what it opens. */
  ariaLabel?: string;
  onClick: () => void;
  variant?: LinkVariant;
}

export function Link({label, ariaLabel, onClick, variant = LINK_VARIANT.CHIP}: LinkProps) {
  if (variant === LINK_VARIANT.INLINE) {
    return (
      <button
        type="button"
        className="nhsn-link__ds-learn-more-inline"
        aria-haspopup={ARIA_HAS_POPUP.DIALOG}
        aria-label={ariaLabel}
        onClick={onClick}>
        <Icon name={ICON_NAME.INFO} size={FINISH_ICON_SIZE} />
        {label}
      </button>
    );
  }

  return (
    <button
      type="button"
      className="nhsn-link__ds-learn-more"
      aria-haspopup={ARIA_HAS_POPUP.DIALOG}
      aria-label={ariaLabel}
      onClick={onClick}>
      {label}
      <Icon name={ICON_NAME.OPEN_DRAWER} size={LINK_ICON_SIZE} />
    </button>
  );
}
