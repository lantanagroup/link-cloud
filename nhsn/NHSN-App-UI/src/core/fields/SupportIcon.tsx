import {icons} from './icons';
import {SUPPORT_ICON_NAME} from './fieldConstants';

export type SupportKind = 'it' | 'mapping' | 'clinical';

export interface SupportIconProps {
  kind: SupportKind;
  size: number;
  /** Already translated. Gives the icon an accessible name; omit when text beside it already says it. */
  label?: string;
}

/** The three recommended-expert glyphs, the prototype's own (`icons.tsx`), in `currentColor`. */
export function SupportIcon({kind, size, label}: SupportIconProps) {
  const {viewBox, body} = icons[SUPPORT_ICON_NAME[kind]];
  return (
    <svg
      className="nhsn-link__ds-support-icon"
      width={size}
      height={size}
      viewBox={viewBox}
      role={label ? 'img' : undefined}
      aria-label={label}
      aria-hidden={label ? undefined : true}
      focusable="false">
      {body}
    </svg>
  );
}
