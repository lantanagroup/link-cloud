import {useId} from 'react';
import {FormInput, FormTextArea} from '@nhsn/nhsn-react-core';
import {describedBy, toRenderProps, valueOf} from './fieldProps';
import {InfoTip} from './InfoTip';

export interface TextFieldProps {
  /** Already translated. */
  label: string;
  value: string;
  onChange: (value: string) => void;
  onBlur?: () => void;
  placeholder?: string;
  /** Any input type, or `textarea`. */
  type?: string;
  required?: boolean;
  /** Already translated help text, shown from the ⓘ icon on hover and keyboard focus. */
  info?: string;
  /** Already resolved by the caller, which owns validation timing. */
  error?: string;
  /** Shown with the hint; marks the field valid, for example "Located · 18 patients". */
  success?: string;
  hint?: string;
  disabled?: boolean;
  width?: string | number;
  maxLength?: number;
  /** With `maxLength`, shows a live "n / max" count. */
  showCount?: boolean;
  rows?: number;
  /** Keeps the label for screen readers but does not draw it, for a field in a row of fields that share one heading. */
  hideLabel?: boolean;
}

export function TextField({
  label,
  value,
  onChange,
  onBlur,
  placeholder,
  type = 'text',
  required = true,
  info,
  error,
  success,
  hint,
  disabled = false,
  width = '100%',
  maxLength,
  showCount = false,
  rows = 5,
  hideLabel = false
}: TextFieldProps) {
  const id = useId();
  const successId = `${id}-success`;
  const showSuccess = Boolean(success) && !error;
  const showHint = Boolean(hint) && !error;
  const isArea = type === 'textarea';

  const renderProps = toRenderProps(
    {id, label, value, error, hint, required, disabled, onBlur},
    {
      type: isArea ? undefined : type,
      rows: isArea ? rows : undefined,
      placeholder,
      maxLength,
      autoComplete: 'off',
      ariaDescribedBy: describedBy(showHint && `${id}_hint`, Boolean(error) && `${id}_error`, showSuccess && successId),
      onChange: (event: unknown) => onChange(valueOf<string>(event) ?? '')
    }
  );

  return (
    <div className={hideLabel ? 'nhsn-link__ds-field nhsn-link__ds-core-field nhsn-link__ds-core-field--label-hidden' : 'nhsn-link__ds-field nhsn-link__ds-core-field'} style={{width}}>
      {isArea ? <FormTextArea {...renderProps} /> : <FormInput {...renderProps} />}
      {info && <InfoTip text={info} className="nhsn-link__ds-core-field-info" />}
      {maxLength !== undefined && showCount && (
        <span className="nhsn-link__ds-count">{`${value.length} / ${maxLength}`}</span>
      )}
      {showSuccess && (
        <span id={successId} role="status" className="nhsn-link__ds-success">
          {success}
        </span>
      )}
    </div>
  );
}
