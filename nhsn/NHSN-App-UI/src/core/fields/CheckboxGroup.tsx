import {useId} from 'react';
import type {ReactNode} from 'react';
import {Button} from './Button';
import {Checkbox} from './Checkbox';
import {GroupFrame} from './layout';
import type {FieldNote, Option} from '../shared/appConstants';
import {
  NEW_BUTTON_SIZE,
  NEW_BUTTON_VARIANT,
  CHECKBOX_GROUP_BULK_MIN_OPTIONS,
  CHECKBOX_GROUP_TWO_COLUMN_MIN_OPTIONS
} from '../shared/appConstants';

export interface CheckboxOption extends Option {
  /** Already translated. A second line under the label. */
  description?: string;
  disabled?: boolean;
}

export interface CheckboxGroupLabels {
  selectAll: string;
  clear: string;
  /** Builds "2 of 5 selected". */
  selectedCount: (selected: number, total: number) => string;
}

export interface CheckboxGroupProps {
  /** Already translated. The question, which names the group. */
  legend: string;
  options: CheckboxOption[];
  /** The chosen values. */
  selected: string[];
  onChange: (selected: string[]) => void;
  /** Needed for the Select all row, which shows from five options. */
  labels: CheckboxGroupLabels;
  required?: boolean;
  hint?: string;
  /** Already resolved by the caller, which owns validation timing. */
  error?: string;
  note?: FieldNote;
  /** A Tooltip shown beside the legend. */
  info?: ReactNode;
}

/**
 * The design's "select all that apply": a vertical list of option cards, with Select all, Clear and a
 * count above it from five options; neither changes a disabled option. For a list too long for this,
 * the design uses a searchable dropdown, which is not built yet.
 */
export function CheckboxGroup({
  legend,
  options,
  selected,
  onChange,
  labels,
  required = true,
  hint,
  error,
  note,
  info
}: CheckboxGroupProps) {
  const id = useId();
  const showBulk = options.length >= CHECKBOX_GROUP_BULK_MIN_OPTIONS;
  const twoColumns = options.length >= CHECKBOX_GROUP_TWO_COLUMN_MIN_OPTIONS;
  const chosenCount = options.filter(option => selected.includes(option.value)).length;

  function toggle(value: string, checked: boolean) {
    onChange(checked ? [...selected, value] : selected.filter(item => item !== value));
  }

  function selectAll() {
    onChange(options.filter(option => !option.disabled || selected.includes(option.value)).map(option => option.value));
  }

  function clear() {
    onChange(options.filter(option => option.disabled && selected.includes(option.value)).map(option => option.value));
  }

  return (
    <GroupFrame id={id} legend={legend} required={required} info={info} hint={hint} error={error} note={note}>
      {showBulk && (
        <div className="nhsn-link__ds-checkbox-group-bulk">
          <Button
            label={labels.selectAll}
            variant={NEW_BUTTON_VARIANT.TERTIARY}
            size={NEW_BUTTON_SIZE.SM}
            iconRight={null}
            onClick={selectAll}
          />
          {chosenCount > 0 && (
            <Button label={labels.clear} variant={NEW_BUTTON_VARIANT.TERTIARY} size={NEW_BUTTON_SIZE.SM} iconRight={null} onClick={clear} />
          )}
          <span className="nhsn-link__ds-checkbox-group-count" aria-live="polite">
            {labels.selectedCount(chosenCount, options.length)}
          </span>
        </div>
      )}
      <div
        className={[
          'nhsn-link__ds-checkbox-group',
          twoColumns && 'nhsn-link__ds-checkbox-group--two',
          error && 'nhsn-link__ds-checkbox-group--error'
        ]
          .filter(Boolean)
          .join(' ')}>
        {options.map(option => (
          <div key={option.value} className="nhsn-link__ds-checkbox-group-option">
            <Checkbox
              label={option.label}
              hint={option.description}
              checked={selected.includes(option.value)}
              disabled={option.disabled}
              onChange={checked => toggle(option.value, checked)}
            />
          </div>
        ))}
      </div>
    </GroupFrame>
  );
}
