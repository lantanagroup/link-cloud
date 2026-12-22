import {icons} from './icons';
import type {IconName} from './icons';
import type {TaskStatus} from '../shared/appConstants';
import {STATUS_ICON_CLASS, STATUS_ICON_GLYPH, STATUS_ICON_SIZE} from '../shared/appConstants';

interface NamedIconProps {
  /** A key of `icons`, for example `"help"`. */
  name: IconName;
  /** The icon's height; the width keeps its proportions. */
  size: number;
  status?: never;
}

interface StatusIconProps {
  /** The design's task-state mark: one glyph per state, a half-filled dot for In progress. */
  status: TaskStatus;
  /** Pixels; a chip passes its smaller size. */
  size?: number;
  name?: never;
}

export type IconProps = NamedIconProps | StatusIconProps;

/** A decorative icon in the text colour, by `name` or as a task `status` mark. The caller gives a status in text. */
export function Icon({name, status, size}: IconProps) {
  if (status) {
    const glyph = STATUS_ICON_GLYPH[status];
    return (
      <span className={`nhsn-link__ds-status ${STATUS_ICON_CLASS[status]}`} aria-hidden="true">
        {glyph ? <Icon name={glyph} size={size ?? STATUS_ICON_SIZE} /> : <span className="nhsn-link__ds-status-half" />}
      </span>
    );
  }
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
