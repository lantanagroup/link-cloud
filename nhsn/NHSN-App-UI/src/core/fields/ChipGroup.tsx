import {useId} from 'react';
import type {ReactNode} from 'react';
import {Checkbox, RadioButton} from '@progress/kendo-react-inputs';
import {GroupFrame} from './layout';
import {Icon} from './Icon';
import type {FieldNote, Option} from '../shared/appConstants';
import {CHIP_ICON_SIZE, ICON_NAME} from '../shared/appConstants';

export interface ChipOption extends Option {
  /** Shown in a small count bubble, for example the patients in a list. */
  count?: number;
  /** Already translated. A small uppercase tag, for example "Soon". */
  tag?: string;
  disabled?: boolean;
}

export interface ChipGroupProps {
  /** Already translated. Names the group. */
  legend: string;
  options: ChipOption[];
  /** The chosen values; at most one when not `multiple`. */
  selected: string[];
  onChange: (selected: string[]) => void;
  /** Checkboxes when true; radios (a segmented choice) when false. */
  multiple?: boolean;
  required?: boolean;
  hint?: string;
  /** Already resolved by the caller, which owns validation timing. */
  error?: string;
  note?: FieldNote;
  /** A Tooltip shown beside the legend. */
  info?: ReactNode;
}

/**
 * The design's selectable chips. Each chip holds a hidden Kendo Checkbox or RadioButton, which
 * keeps the native keyboard model.
 */
export function ChipGroup({
  legend,
  options,
  selected,
  onChange,
  multiple = true,
  required = false,
  hint,
  error,
  note,
  info
}: ChipGroupProps) {
  const id = useId();

  function toggle(value: string) {
    if (!multiple) {
      onChange([value]);
      return;
    }
    onChange(selected.includes(value) ? selected.filter(item => item !== value) : [...selected, value]);
  }

  return (
    <GroupFrame id={id} legend={legend} required={required} info={info} hint={hint} error={error} note={note}>
      <div className={error ? 'nhsn-link__ds-chip-group nhsn-link__ds-chip-group--error' : 'nhsn-link__ds-chip-group'}>
        {options.map(option => {
          const checked = selected.includes(option.value);
          return (
            <label key={option.value} className="nhsn-link__ds-chip-option">
              <span className="nhsn-link__ds-chip-input">
                {multiple ? (
                  <Checkbox value={checked} disabled={option.disabled} onChange={() => toggle(option.value)} />
                ) : (
                  <RadioButton name={id} value={option.value} checked={checked} disabled={option.disabled} onChange={() => toggle(option.value)} />
                )}
              </span>
              <span className="nhsn-link__ds-chip-face">
                {multiple && checked && <Icon name={ICON_NAME.CHECK} size={CHIP_ICON_SIZE} />}
                {option.label}
                {option.tag && <span className="nhsn-link__ds-chip-tag">{option.tag}</span>}
                {option.count !== undefined && <span className="nhsn-link__ds-chip-count">{option.count}</span>}
              </span>
            </label>
          );
        })}
      </div>
    </GroupFrame>
  );
}
