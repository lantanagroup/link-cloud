import {useId} from 'react';
import type {ReactNode} from 'react';
import {NumericTextBox} from '@progress/kendo-react-inputs';
import {Button} from './Button';
import {FieldFrame, fieldDescribedBy} from './layout';
import type {FieldNote} from '../shared/appConstants';
import {BUTTON_KIND, ICON_NAME, STEPPER_NUMBER_FORMAT} from '../shared/appConstants';

export interface NumberStepperProps {
  /** Already translated. */
  label: string;
  /** `''` while the user has cleared the box to retype. */
  value: number | '';
  onChange: (value: number | '') => void;
  onBlur?: () => void;
  min: number;
  max: number;
  step?: number;
  /** Already translated, for example "minutes". */
  unit?: string;
  /** Already translated accessible name for the − button, for example "Decrease Max Concurrent Requests". */
  decreaseLabel: string;
  /** Already translated accessible name for the + button. */
  increaseLabel: string;
  required?: boolean;
  hint?: string;
  /** Already resolved by the caller, which owns validation timing. */
  error?: string;
  note?: FieldNote;
  /** A Tooltip shown beside the label. */
  info?: ReactNode;
}

/** The design's stepper: − and + either side of a whole-number Kendo NumericTextBox. */
export function NumberStepper({
  label,
  value,
  onChange,
  onBlur,
  min,
  max,
  step = 1,
  unit,
  decreaseLabel,
  increaseLabel,
  required = true,
  hint,
  error,
  note,
  info
}: NumberStepperProps) {
  const id = useId();
  const hasValue = value !== '';

  return (
    <FieldFrame id={id} label={label} required={required} info={info} hint={hint} error={error} note={note}>
      <div className={error ? 'nhsn-link__ds-stepper nhsn-link__ds-stepper--error' : 'nhsn-link__ds-stepper'}>
        <Button
          kind={BUTTON_KIND.ICON}
          icon={ICON_NAME.MINUS}
          label={decreaseLabel}
          disabled={hasValue && value <= min}
          onClick={() => onChange(hasValue ? Math.max(min, value - step) : min)}
        />
        <NumericTextBox
          id={id}
          className="nhsn-link__ds-stepper-input"
          value={hasValue ? value : null}
          min={min}
          max={max}
          step={step}
          format={STEPPER_NUMBER_FORMAT}
          spinners={false}
          required={required}
          valid={!error}
          ariaDescribedBy={fieldDescribedBy(id, {hint, error, note})}
          onChange={event => onChange(event.value === null ? '' : Math.trunc(event.value))}
          onBlur={() => onBlur?.()}
        />
        {unit && <span className="nhsn-link__ds-stepper-unit">{unit}</span>}
        <Button
          kind={BUTTON_KIND.ICON}
          icon={ICON_NAME.PLUS}
          label={increaseLabel}
          disabled={hasValue && value >= max}
          onClick={() => onChange(hasValue ? Math.min(max, value + step) : min)}
        />
      </div>
    </FieldFrame>
  );
}
