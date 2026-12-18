import type {MouseEvent} from 'react';
import type {IconType} from 'react-icons';
import {LuSquareArrowRight} from 'react-icons/lu';
import {Icon} from './Icon';
import type {IconName} from './icons';
import {ICON_NAME, LINK_ICON_SIZE} from './fieldConstants';
import {ARIA_HAS_POPUP, LINK_VARIANT_CLASS} from '../shared/appConstants';
import '../nhsn-tokens.css';

/** `learn-more` is the design's NhsnLink chip that opens the Help drawer; the others are plain text links. */
export type LinkVariant = 'learn-more' | 'inline' | 'chip' | 'chip-lg';

export interface LinkProps {
  /** Already translated. */
  label: string;
  /** Already translated. Names the topic when the visible label alone does not, for example "Learn more: Collecting information". */
  ariaLabel?: string;
  variant?: LinkVariant;
  /** Already translated lead-in such as "Learn more:". */
  prefix?: string;
  /** Defaults to the open-drawer icon for `learn-more` and a square arrow otherwise; pass `null` for none. */
  icon?: IconName | IconType | null;
  iconPosition?: 'left' | 'right';
  /** Pixel size of the icon. Defaults to the standard link icon size. */
  iconSize?: number;
  /** Set when the link toggles a disclosure; renders `aria-expanded`. */
  expanded?: boolean;
  /** Id of the element the link toggles; renders `aria-controls`. */
  controls?: string;
  onClick?: (event: MouseEvent<HTMLButtonElement>) => void;
}

/** The design's NhsnLink. By default a "Learn more" chip that opens the Help drawer at one topic. */
export function Link({
  label,
  ariaLabel,
  variant = 'learn-more',
  prefix,
  icon,
  iconPosition = 'right',
  iconSize = LINK_ICON_SIZE,
  expanded,
  controls,
  onClick
}: LinkProps) {
  const learnMore = variant === 'learn-more';
  const glyph = icon === undefined ? (learnMore ? ICON_NAME.OPEN_DRAWER : LuSquareArrowRight) : icon;
  const iconNode = !glyph ? null : typeof glyph === 'string' ? (
    <Icon name={glyph} size={iconSize} />
  ) : (
    <LinkGlyph icon={glyph} size={iconSize} />
  );

  const button = (
    <button
      type="button"
      className={learnMore ? 'nhsn-link__ds-learn-more' : `nhsn-link__ds-link ${LINK_VARIANT_CLASS[variant]}`}
      aria-label={ariaLabel}
      aria-haspopup={learnMore ? ARIA_HAS_POPUP.DIALOG : undefined}
      aria-expanded={expanded}
      aria-controls={controls}
      onClick={onClick}>
      {iconPosition === 'left' && iconNode}
      {learnMore ? label : <span className="nhsn-link__ds-link-text">{label}</span>}
      {iconPosition !== 'left' && iconNode}
    </button>
  );

  if (learnMore && !prefix) {
    return button;
  }

  return (
    <span className="nhsn-link__ds-link-wrap">
      {prefix && <span className="nhsn-link__ds-link-prefix">{prefix}</span>}
      {button}
    </span>
  );
}

function LinkGlyph({icon: Glyph, size}: {icon: IconType; size: number}) {
  return <Glyph size={size} aria-hidden="true" focusable="false" />;
}
