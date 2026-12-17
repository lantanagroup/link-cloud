import {useId} from 'react';
import {MistFormLabel, REQUIRED} from '@nhsn/nhsn-react-core';
import {FieldWrapper} from '@progress/kendo-react-form';
import {NumericTextBox} from '@progress/kendo-react-inputs';
import {Error as KendoError, Hint} from '@progress/kendo-react-labels';
import {LuMinus, LuPlus} from 'react-icons/lu';
import {describedBy} from './fieldProps';

export interface NumberStepperProps {
  /** Already translated. */
  label: string;
  /** `''` while the user has cleared the box to retype. */
  value: number | '';
  onChange: (value: number | '') => void;
  onBlur?: () => void;
  min?: number;
  max?: number;
  step?: number;
  /** Already translated, for example "minutes". */
  unit?: string;
  required?: boolean;
  /** Already translated accessible name for the − button, for example "Decrease Max Concurrent Requests". */
  decreaseLabel: string;
  /** Already translated accessible name for the + button. */
  increaseLabel: string;
  error?: string;
  hint?: string;
  width?: string | number;
}

export function NumberStepper({
  label,
  value,
  onChange,
  onBlur,
  min = 1,
  max = 8,
  step = 1,
  unit,
  required = true,
  decreaseLabel,
  increaseLabel,
  error,
  hint,
  width = '100%'
}: NumberStepperProps) {
  const id = useId();
  const errorId = `${id}_error`;
  const hintId = `${id}_hint`;
  const hasValue = value !== '';
  const atMin = hasValue && value <= min;
  const atMax = hasValue && value >= max;
  const showHint = Boolean(hint) && !error;

  return (
    <div className="nhsn-link__ds-field nhsn-link__ds-field--tight nhsn-link__ds-core-field" style={{width}}>
      <FieldWrapper>
        <MistFormLabel editorId={id} editorValid={!error} required={required ? REQUIRED.YES : REQUIRED.NO}>
          {label}
        </MistFormLabel>
        <div className={`nhsn-link__ds-stepper${error ? ' nhsn-link__ds-stepper--error' : ''}`}>
          <button
            type="button"
            className="nhsn-link__ds-stepper-button"
            aria-label={decreaseLabel}
            disabled={atMin}
            onClick={() => onChange(hasValue ? Math.max(min, value - step) : min)}>
            <LuMinus size={18} aria-hidden="true" focusable="false" />
          </button>
          <NumericTextBox
            id={id}
            className="nhsn-link__ds-core-stepper-input"
            value={hasValue ? value : null}
            min={min}
            max={max}
            step={step}
            format="n0"
            spinners={false}
            valid={!error}
            required={required}
            ariaDescribedBy={describedBy(showHint && hintId, Boolean(error) && errorId)}
            onChange={event => onChange(event.value === null ? '' : Math.trunc(event.value))}
            onBlur={() => onBlur?.()}
          />
          {unit && <span className="nhsn-link__ds-stepper-unit">{unit}</span>}
          <button
            type="button"
            className="nhsn-link__ds-stepper-button"
            aria-label={increaseLabel}
            disabled={atMax}
            onClick={() => onChange(hasValue ? Math.min(max, value + step) : min)}>
            <LuPlus size={18} aria-hidden="true" focusable="false" />
          </button>
        </div>
        {showHint && <Hint id={hintId}>{hint}</Hint>}
        {error && <KendoError id={errorId}>{error}</KendoError>}
      </FieldWrapper>
    </div>
  );
}
