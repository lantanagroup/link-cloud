import {Icon} from './Icon';
import {ARIA_HAS_POPUP, ICON_NAME, LINK_ICON_SIZE} from '../shared/appConstants';

export interface LinkProps {
  /** Already translated. */
  label: string;
  onClick: () => void;
}

/** The design's NhsnLink as a "Learn more" chip: opens the Help drawer at one topic. */
export function Link({label, onClick}: LinkProps) {
  return (
    <button
      type="button"
      className="nhsn-link__ds-learn-more"
      aria-haspopup={ARIA_HAS_POPUP.DIALOG}
      onClick={onClick}>
      {label}
      <Icon name={ICON_NAME.OPEN_DRAWER} size={LINK_ICON_SIZE} />
    </button>
  );
}
