import {Button} from './Button';
import {Icon} from './Icon';
import type {IconName} from './icons';
import type {ChipTone, TaskStatus} from '../shared/appConstants';
import {BUTTON_KIND, CHIP_TONE, CHIP_ICON_SIZE, CHIP_TONE_CLASS, ICON_NAME, TASK_STATUS_CHIP_TONE} from '../shared/appConstants';

export type ChipRemove =
  | {onRemove?: undefined; removeLabel?: undefined}
  | {
      onRemove: () => void;
      /** Already translated, for example "Remove 1234". */
      removeLabel: string;
    };

export type ChipProps = ChipRemove & {
  /** Already translated, for example "Complete" or "You". */
  label: string;
  /** A task state: sets the tone and draws the state's mark. */
  status?: TaskStatus;
  /** Label override; with `status` it also overrides that state's tone. */
  tone?: ChipTone;
  /** Drawn before the label when there is no `status`. */
  icon?: IconName;
  /** Pixel size of `icon`. Defaults to CHIP_ICON_SIZE. */
  iconSize?: number;
};

/** The design's status chip, tag and removable selection. */
export function Chip({label, status, tone, icon, iconSize = CHIP_ICON_SIZE, onRemove, removeLabel}: ChipProps) {
  const chipTone = tone ?? (status ? TASK_STATUS_CHIP_TONE[status] : CHIP_TONE.NEUTRAL);

  return (
    <span className={`nhsn-link__ds-chip ${CHIP_TONE_CLASS[chipTone]}`}>
      {status ? <Icon status={status} size={CHIP_ICON_SIZE} /> : icon && <Icon name={icon} size={iconSize} />}
      <span>{label}</span>
      {onRemove && <Button kind={BUTTON_KIND.ICON} icon={ICON_NAME.CLOSE} iconSize={CHIP_ICON_SIZE} label={removeLabel} onClick={onRemove} />}
    </span>
  );
}
