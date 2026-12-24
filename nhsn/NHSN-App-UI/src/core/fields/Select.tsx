import {useEffect, useId, useMemo, useState} from 'react';
import type {ReactNode} from 'react';
import {ComboBox, DropDownList} from '@progress/kendo-react-dropdowns';
import {FieldFrame, fieldDescribedBy} from './layout';
import type {FieldNote, Option} from '../shared/appConstants';
import {
  FIELD_ID_SUFFIX,
  OPTION_KEY,
  OPTION_TEXT,
  SELECT_POPUP_MARKER_PREFIX,
  SELECT_POPUP_MARKER_STRIP,
  SELECT_SCROLL_END_THRESHOLD
} from '../shared/appConstants';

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
  /**
   * With `searchable`: the caller filters, for example on the server, and `options` are already the
   * matches. Called with the typed text; the list is not filtered again here.
   */
  onSearch?: (text: string) => void;
  /** Called when the open list is scrolled to its end, so the caller can load the next page of `options`. */
  onScrollEnd?: () => void;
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
 * The popup opens in the component root, not in `document.body`, so the embed styles reach it,
 * and not in the field, so a table's scroll region around the field does not clip it.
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
  onSearch,
  onScrollEnd,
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
  const popupContainer = useMemo(() => field?.closest<HTMLElement>('.nhsn-link') ?? field, [field]);
  const popupMarker = `${SELECT_POPUP_MARKER_PREFIX}${generatedId.replace(SELECT_POPUP_MARKER_STRIP, '')}`;
  const [filter, setFilter] = useState('');
  const selected = options.find(option => option.value === value) ?? null;
  const filtered = useMemo(() => {
    const needle = filter.trim().toLowerCase();
    return needle && !onSearch ? options.filter(option => option.label.toLowerCase().includes(needle)) : options;
  }, [options, filter, onSearch]);

  // The root holds every Select's popup, so the marker picks out this one's list.
  useEffect(() => {
    if (!popupContainer || !onScrollEnd) {
      return;
    }
    const handleScroll = (event: Event) => {
      const list = event.target as HTMLElement;
      if (!list.closest?.(`.${popupMarker}`)) {
        return;
      }
      if (list.scrollTop + list.clientHeight >= list.scrollHeight - SELECT_SCROLL_END_THRESHOLD) {
        onScrollEnd();
      }
    };
    popupContainer.addEventListener('scroll', handleScroll, true);
    return () => popupContainer.removeEventListener('scroll', handleScroll, true);
  }, [popupContainer, popupMarker, onScrollEnd]);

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
    popupSettings: popupContainer ? {appendTo: popupContainer, popupClass: `nhsn-link__ds-select-popup ${popupMarker}`} : undefined,
    onBlur: () => onBlur?.()
  };

  return (
    <div ref={setField} className="nhsn-link__ds-select-field">
      <FieldFrame id={id} label={label} required={required} hideLabel={hideLabel} info={info} hint={hint} error={error} note={note}>
        {searchable ? (
          <ComboBox
            {...shared}
            data={filtered}
            placeholder={placeholder}
            filterable
            onFilterChange={event => {
              const text = event.filter.value ?? '';
              setFilter(text);
              onSearch?.(text);
            }}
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
