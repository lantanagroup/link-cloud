import {useId, useMemo, useState} from 'react';
import type {ReactNode} from 'react';
import {ComboBox, DropDownList} from '@progress/kendo-react-dropdowns';
import {FieldFrame, fieldDescribedBy} from './layout';
import type {FieldNote, Option} from '../shared/appConstants';
import {FIELD_ID_SUFFIX, OPTION_KEY, OPTION_TEXT} from '../shared/appConstants';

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
  /** Called with a chosen option's value; picking the placeholder or clearing the text does not call it. */
  onChange: (value: T) => void;
  onBlur?: () => void;
  /** Already translated, for example "Choose a time zone…". */
  placeholder?: string;
  /** Type to filter: the list opens as you type, as for the HSLOC and code fields. */
  searchable?: boolean;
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

/**
 * The design's select, on the Kendo DropDownList, or the ComboBox when `searchable`.
 * The popup opens inside the field, not in `document.body`, so the embed styles reach it.
 */
export function Select<T extends string = string>({
  id: idProp,
  label,
  options,
  value,
  onChange,
  onBlur,
  placeholder,
  searchable = false,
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
  const [popupContainer, setPopupContainer] = useState<HTMLDivElement | null>(null);
  const [filter, setFilter] = useState('');
  const selected = options.find(option => option.value === value) ?? null;
  const filtered = useMemo(() => {
    const needle = filter.trim().toLowerCase();
    return needle ? options.filter(option => option.label.toLowerCase().includes(needle)) : options;
  }, [options, filter]);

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
    popupSettings: popupContainer ? {appendTo: popupContainer} : undefined,
    onBlur: () => onBlur?.()
  };

  return (
    <div ref={setPopupContainer} className="nhsn-link__ds-select-field">
      <FieldFrame id={id} label={label} required={required} hideLabel={hideLabel} info={info} hint={hint} error={error} note={note}>
        {searchable ? (
          <ComboBox
            {...shared}
            data={filtered}
            placeholder={placeholder}
            filterable
            onFilterChange={event => setFilter(event.filter.value ?? '')}
            onClose={() => setFilter('')}
            onChange={event => {
              setFilter('');
              choose(event.value as SelectOption<T> | null);
            }}
          />
        ) : (
          <DropDownList
            {...shared}
            data={options}
            defaultItem={placeholder ? {[OPTION_KEY]: '', [OPTION_TEXT]: placeholder} : undefined}
            onChange={event => choose(event.value as SelectOption<T> | null)}
          />
        )}
      </FieldFrame>
    </div>
  );
}
