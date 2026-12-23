import {useId} from 'react';
import type {ReactNode} from 'react';
import {Input, TextArea} from '@progress/kendo-react-inputs';
import {FieldFrame, fieldDescribedBy} from './layout';
import {Icon} from './Icon';
import type {FieldNote, TextFieldType} from '../shared/appConstants';
import {
  TEXT_FIELD_TYPE,
  COUNT_SEPARATOR,
  FIELD_ID_SUFFIX,
  ICON_NAME,
  INPUT_ICON_SIZE,
  TEXT_FIELD_DEFAULT_ROWS,
  TEXT_FIELD_NARROW_TYPES
} from '../shared/appConstants';

export interface TextFieldProps {
  /** Already translated. */
  label: string;
  value: string;
  onChange: (value: string) => void;
  onBlur?: () => void;
  /** `multiline` is a text area; `date` and `time` use the browser's own pickers. */
  type?: TextFieldType;
  /** Already translated. */
  placeholder?: string;
  required?: boolean;
  optional?: string;
  /** Already translated; shown between the label and the box. */
  hint?: string;
  /** Already resolved by the caller, which owns validation timing. */
  error?: string;
  /** An inline note under the box, for example the time zone a time is in. */
  note?: FieldNote;
  /** A Tooltip shown beside the label. */
  info?: ReactNode;
  disabled?: boolean;
  /** For `multiline`, also shows a live "n / max" count. */
  maxLength?: number;
  rows?: number;
  /** Buttons under a `multiline` field, such as the CSV upload and download actions. */
  actions?: ReactNode;
  hideLabel?: boolean;
}

/** The design's text field: single line, date, time, search or multi-line, on the Kendo Input and TextArea. */
export function TextField({
  label,
  value,
  onChange,
  onBlur,
  type = TEXT_FIELD_TYPE.TEXT,
  placeholder,
  required = true,
  optional,
  hint,
  error,
  note,
  info,
  disabled = false,
  maxLength,
  rows = TEXT_FIELD_DEFAULT_ROWS,
  actions,
  hideLabel = false
}: TextFieldProps) {
  const id = useId();
  const multiline = type === TEXT_FIELD_TYPE.MULTILINE;
  const counted = multiline && maxLength !== undefined;
  const countId = `${id}${FIELD_ID_SUFFIX.COUNT}`;
  const ariaDescribedBy = fieldDescribedBy(id, {hint, error, note}, counted && countId);

  const footer = (counted || actions) && (
    <div className="nhsn-link__ds-text-field-footer">
      {actions && <div className="nhsn-link__ds-text-field-actions">{actions}</div>}
      {counted && (
        <span id={countId} className="nhsn-link__ds-text-field-count">{`${value.length}${COUNT_SEPARATOR}${maxLength}`}</span>
      )}
    </div>
  );

  return (
    <FieldFrame id={id} label={label} required={required} optional={optional} hideLabel={hideLabel} info={info} hint={hint} error={error} note={note} footer={footer}>
      {multiline ? (
        <TextArea
          id={id}
          className="nhsn-link__ds-input nhsn-link__ds-input--multiline"
          value={value}
          rows={rows}
          maxLength={maxLength}
          placeholder={placeholder}
          required={required}
          disabled={disabled}
          valid={!error}
          ariaDescribedBy={ariaDescribedBy}
          onChange={event => onChange(String(event.value ?? ''))}
          onBlur={() => onBlur?.()}
        />
      ) : (
        <div className={type === TEXT_FIELD_TYPE.SEARCH ? 'nhsn-link__ds-text-field-search' : undefined}>
          {type === TEXT_FIELD_TYPE.SEARCH && <Icon name={ICON_NAME.SEARCH} size={INPUT_ICON_SIZE} />}
          <Input
            id={id}
            className={TEXT_FIELD_NARROW_TYPES.has(type) ? 'nhsn-link__ds-input nhsn-link__ds-input--narrow' : 'nhsn-link__ds-input'}
            type={type}
            value={value}
            maxLength={maxLength}
            placeholder={placeholder}
            required={required}
            disabled={disabled}
            valid={!error}
            autoComplete="off"
            ariaDescribedBy={ariaDescribedBy}
            onChange={event => onChange(String(event.value ?? ''))}
            onBlur={() => onBlur?.()}
          />
        </div>
      )}
    </FieldFrame>
  );
}
