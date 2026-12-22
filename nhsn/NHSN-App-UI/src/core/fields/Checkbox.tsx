import {useId} from 'react';
import {Checkbox as KendoCheckbox} from '@progress/kendo-react-inputs';
import {Hint} from '@progress/kendo-react-labels';
import {FieldError} from './layout';
import {describedBy} from './fieldProps';
import {FIELD_ID_SUFFIX} from '../shared/appConstants';

export interface CheckboxProps {
  /** Already translated. */
  label: string;
  checked: boolean;
  onChange: (checked: boolean) => void;
  required?: boolean;
  disabled?: boolean;
  /** Already translated, under the label; for a disabled box, say what is missing. */
  hint?: string;
  /** Already resolved by the caller. */
  error?: string;
}

/** The design's checkbox: a 22px box beside its label, on the Kendo Checkbox. */
export function Checkbox({label, checked, onChange, required = false, disabled = false, hint, error}: CheckboxProps) {
  const id = useId();
  const hintId = `${id}${FIELD_ID_SUFFIX.HINT}`;
  const errorId = `${id}${FIELD_ID_SUFFIX.MESSAGE}`;

  return (
    <div className="nhsn-link__ds-checkbox">
      <KendoCheckbox
        id={id}
        value={checked}
        label={label}
        required={required}
        disabled={disabled}
        valid={!error}
        ariaDescribedBy={describedBy(Boolean(hint) && hintId, Boolean(error) && errorId)}
        onChange={event => onChange(Boolean(event.value))}
      />
      {hint && (
        <Hint id={hintId} className="nhsn-link__ds-checkbox-hint">
          {hint}
        </Hint>
      )}
      {error && <FieldError id={errorId} text={error} className="nhsn-link__ds-checkbox-hint" />}
    </div>
  );
}
