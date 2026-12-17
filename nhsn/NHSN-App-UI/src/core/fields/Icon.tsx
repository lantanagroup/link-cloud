import {icons} from './icons';
import type {IconName} from './icons';
import '../nhsn-tokens.css';

export interface IconProps {
  /** A key of `icons`, for example `"help"`. */
  name: IconName;
  /** The icon's height; the width keeps its proportions. */
  size: number;
}

/** A decorative icon in the text colour. */
export function Icon({name, size}: IconProps) {
  const {viewBox, body} = icons[name];
  const [, , width, height] = viewBox.split(' ').map(Number);
  return (
    <svg
      className="nhsn-link__ds-icon"
      viewBox={viewBox}
      width={(size * width) / height}
      height={size}
      focusable="false"
      aria-hidden="true">
      {body}
    </svg>
  );
}
