import type {MouseEvent} from 'react';
import type {IconType} from 'react-icons';
import {LuSquareArrowRight} from 'react-icons/lu';
import {LINK_ICON_SIZE, LINK_VARIANT_CLASS} from '../shared/appConstants';

export type LinkVariant = 'inline' | 'chip' | 'chip-lg';

export interface LinkProps {
  /** Already translated. */
  label: string;
  /** Already translated lead-in such as "Learn more:". */
  prefix?: string;
  variant?: LinkVariant;
  /** Defaults to a square arrow; pass `null` for none. */
  icon?: IconType | null;
  iconPosition?: 'left' | 'right';
  /** Already translated. Names the topic when the visible label alone does not, for example "Learn more: Collecting information". */
  ariaLabel?: string;
  /** Set when the link toggles a disclosure; renders `aria-expanded`. */
  expanded?: boolean;
  /** Id of the element the link toggles; renders `aria-controls`. */
  controls?: string;
  onClick?: (event: MouseEvent<HTMLButtonElement>) => void;
}



export function Link({
  label,
  prefix,
  variant = 'inline',
  icon: Icon = LuSquareArrowRight,
  iconPosition = 'right',
  ariaLabel,
  expanded,
  controls,
  onClick
}: LinkProps) {
  const icon = Icon ? <Icon size={LINK_ICON_SIZE[variant]} aria-hidden="true" focusable="false" /> : null;

  return (
    <span className="nhsn-link__ds-link-wrap">
      {prefix && <span className="nhsn-link__ds-link-prefix">{prefix}</span>}
      <button
        type="button"
        className={`nhsn-link__ds-link ${LINK_VARIANT_CLASS[variant]}`}
        aria-label={ariaLabel}
        aria-expanded={expanded}
        aria-controls={controls}
        onClick={onClick}>
        {iconPosition === 'left' && icon}
        <span className="nhsn-link__ds-link-text">{label}</span>
        {iconPosition !== 'left' && icon}
      </button>
    </span>
  );
}
