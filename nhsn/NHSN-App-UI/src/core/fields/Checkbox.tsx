import {useId} from 'react';
import {FormCheckbox} from '@nhsn/nhsn-react-core';
import {toRenderProps, valueOf} from './fieldProps';

export interface CheckboxProps {
  /** Already translated. */
  label: string;
  checked: boolean;
  onChange: (checked: boolean) => void;
  required?: boolean;
  disabled?: boolean;
  /** Already translated. Explains what is missing; shown only while disabled. */
  hint?: string;
  error?: string;
  size?: 'md' | 'sm';
}

export function Checkbox({
  label,
  checked,
  onChange,
  required = true,
  disabled = false,
  hint,
  error,
  size = 'md'
}: CheckboxProps) {
  const id = useId();

  return (
    <div className={`nhsn-link__ds-checkbox nhsn-link__ds-core-field${size === 'sm' ? ' nhsn-link__ds-core-checkbox--sm' : ''}`}>
      <FormCheckbox
        {...toRenderProps(
          {id, label, value: checked, error, hint: disabled ? hint : undefined, required, disabled},
          {onChange: (event: unknown) => onChange(Boolean(valueOf<boolean>(event)))}
        )}
      />
    </div>
  );
}
