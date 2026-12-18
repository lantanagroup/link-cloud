import {SupportIcon} from './SupportIcon';
import type {SupportKind} from './SupportIcon';

export interface SupportTagProps {
  kind: SupportKind;
  /** sm = inline or legend ("Needs …"); lg = Recommended Support heading. */
  size?: 'sm' | 'lg';
  /** Already translated. Shown beside the icon, and used as its name when `showLabel` is false. */
  label: string;
  showLabel?: boolean;
  /** Pixel size of the icon. Defaults to 14 for `sm` and 20 for `lg`. */
  iconSize?: number;
  /** For Not Available tasks. */
  dimmed?: boolean;
}

export function SupportTag({kind, size = 'sm', label, showLabel = true, dimmed = false, iconSize}: SupportTagProps) {
  return (
    <span className={`nhsn-link__ds-support-tag${dimmed ? ' nhsn-link__ds-support-tag--dimmed' : ''}`} title={label}>
      <SupportIcon kind={kind} size={iconSize ?? (size === 'lg' ? 20 : 14)} label={showLabel ? undefined : label} />
      {showLabel && <span>{label}</span>}
    </span>
  );
}
