import {useEffect, useId, useMemo, useState} from 'react';
import type {ReactNode} from 'react';
import {DropDownList} from '@progress/kendo-react-dropdowns';
import {FieldFrame, fieldDescribedBy} from './layout';
import type {FieldNote, Option} from '../shared/appConstants';
import {FIELD_ID_SUFFIX, OPTION_KEY, OPTION_TEXT, SELECT_POPUP_CLASS, SELECT_POPUP_ROOT_SELECTOR} from '../shared/appConstants';

/** One choice in a `Select`; `T` narrows the value, for example to a union of modes. */
export type SelectOption<T extends string = string> = Option<T>;

export interface SelectProps<T extends string = string> {
  /** Sets the control's id, for a test or a label elsewhere to find it; a generated one is used when omitted. */
  id?: string;
  /** Already translated. */
  label: string;
  options: Array<SelectOption<T>>;
  /** `''` while nothing is chosen. */
  value: T | '';
  /** Called with a chosen option's value; picking the placeholder does not call it. */
  onChange: (value: T) => void;
  onBlur?: () => void;
  /** Already translated, for example "Choose a time zone…". */
  placeholder?: string;
  required?: boolean;
  hint?: string;
  /** Already resolved by the caller, which owns validation timing. */
  error?: string;
  note?: FieldNote;
  /** A Tooltip shown beside the label. */
  info?: ReactNode;
  disabled?: boolean;
  hideLabel?: boolean;
}

/** The design's select, on the Kendo DropDownList. For choosing from a search, use `TypeAhead`. */
export function Select<T extends string = string>({
  id: idProp,
  label,
  options,
  value,
  onChange,
  onBlur,
  placeholder,
  required = true,
  hint,
  error,
  note,
  info,
  disabled = false,
  hideLabel = false
}: SelectProps<T>) {
  const generatedId = useId();
  const id = idProp ?? generatedId;
  const [field, setField] = useState<HTMLDivElement | null>(null);
  const popupContainer = useMemo(() => field?.closest<HTMLElement>(SELECT_POPUP_ROOT_SELECTOR) ?? field, [field]);
  const selected = options.find(option => option.value === value) ?? null;
  useEffect(() => {
    const control = field?.querySelector('[role="combobox"]');
    if (error) {
      control?.setAttribute('aria-invalid', 'true');
    } else {
      control?.removeAttribute('aria-invalid');
    }
  }, [field, error]);

  function choose(option: SelectOption<T> | null) {
    if (option && option.value !== '') {
      onChange(option.value);
    }
  }

  const shared = {
    id,
    className: 'nhsn-link__ds-select',
    textField: OPTION_TEXT,
    dataItemKey: OPTION_KEY,
    value: selected,
    required,
    disabled,
    valid: !error,
    ariaLabelledBy: `${id}${FIELD_ID_SUFFIX.LABEL}`,
    ariaDescribedBy: fieldDescribedBy(id, {hint, error, note}),
    popupSettings: popupContainer ? {appendTo: popupContainer, popupClass: SELECT_POPUP_CLASS} : undefined,
    onBlur: () => onBlur?.()
  };

  return (
    <div ref={setField} className="nhsn-link__ds-select-field">
      <FieldFrame id={id} label={label} required={required} hideLabel={hideLabel} info={info} hint={hint} error={error} note={note}>
        <DropDownList
          {...shared}
          data={options}
          defaultItem={placeholder ? {[OPTION_KEY]: '', [OPTION_TEXT]: placeholder} : undefined}
          onChange={event => choose(event.value as SelectOption<T> | null)}
        />
      </FieldFrame>
    </div>
  );
}
