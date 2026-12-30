import {useEffect, useId, useMemo, useState} from 'react';
import {ComboBox} from '@progress/kendo-react-dropdowns';
import {FieldFrame, fieldDescribedBy} from './layout';
import type {Option} from '../shared/appConstants';
import {
  COMBOBOX_CLEAR_SELECTOR,
  COMBOBOX_OPEN_KEYS,
  FIELD_ID_SUFFIX,
  OPTION_KEY,
  OPTION_TEXT,
  SELECT_POPUP_MARKER_PREFIX,
  SELECT_POPUP_MARKER_STRIP,
  SELECT_POPUP_ROOT_SELECTOR,
  SELECT_SCROLL_END_THRESHOLD
} from '../shared/appConstants';

export interface TypeAheadProps {
  /** Sets the control's id; a generated one is used when omitted. */
  id?: string;
  /** Already translated. */
  label: string;
  hideLabel?: boolean;
  /** The chosen option, or `null`. Shown even when it is not in `options`, for example a saved choice outside the current search. */
  value: Option | null;
  /** What the search found, listed as given: the caller filters, for example on a server. */
  options: Option[];
  /** Called with the typed text; the caller decides when to search and what to put in `options`. */
  onSearch: (text: string) => void;
  /** Called with the chosen option, or `null` when the text or the clear button empties the choice. */
  onChange: (option: Option | null) => void;
  onBlur?: () => void;
  /** Shows the list's loading indicator while `options` are being fetched. */
  loading?: boolean;
  /** Already translated. */
  placeholder?: string;
  /** Already translated; shown in the open list when `options` is empty, for example "Type at least 3 characters". */
  noOptionsText: string;
  required?: boolean;
  hint?: string;
  /** Already resolved by the caller, which owns validation timing. */
  error?: string;
  disabled?: boolean;
  /** Where the open list is drawn. Defaults to the component root, so a scrolling table does not clip the list. */
  popupContainer?: HTMLElement | null;
  /** Called when the open list is scrolled to its end, so the caller can load the next page of `options`. */
  onScrollEnd?: () => void;
}

/**
 * A text box that lists what the caller found for the typed text, for choosing one result of a search
 * (the CPT and SNOMED codes). Unlike `Select`, it never filters `options` itself. On the Kendo ComboBox.
 */
export function TypeAhead({
  id: idProp,
  label,
  hideLabel = false,
  value,
  options,
  onSearch,
  onChange,
  onBlur,
  loading = false,
  placeholder,
  noOptionsText,
  required = true,
  hint,
  error,
  disabled = false,
  popupContainer: popupContainerProp,
  onScrollEnd
}: TypeAheadProps) {
  const generatedId = useId();
  const id = idProp ?? generatedId;
  const [fieldContainer, setFieldContainer] = useState<HTMLDivElement | null>(null);
  const rootContainer = useMemo(() => fieldContainer?.closest<HTMLElement>(SELECT_POPUP_ROOT_SELECTOR) ?? fieldContainer, [fieldContainer]);
  const popupContainer = popupContainerProp ?? rootContainer;
  const popupMarker = `${SELECT_POPUP_MARKER_PREFIX}${id.replace(SELECT_POPUP_MARKER_STRIP, '')}`;
  const [typed, setTyped] = useState('');
  const [arrowed, setArrowed] = useState<Option | null>(null);
  const [open, setOpen] = useState(false);
  const search = (text: string) => {
    setTyped(text);
    onSearch(text);
  };
  const onChoose = (chosen: Option | null) => {
    setArrowed(null);
    search('');
    onChange(chosen);
  };
  const data = useMemo(
    () => (typed === '' && value && !options.some(option => option[OPTION_KEY] === value[OPTION_KEY]) ? [value, ...options] : options),
    [typed, value, options]
  );

  useEffect(() => {
    if (typed === '' || options.length === 0) {
      return;
    }
    setArrowed(current => (current && options.some(option => option[OPTION_KEY] === current[OPTION_KEY]) ? current : options[0]));
  }, [typed, options]);

  useEffect(() => {
    if (!popupContainer || !arrowed) {
      return;
    }
    const handleClick = (event: Event) => {
      const item = (event.target as HTMLElement).closest?.(`.${popupMarker} .k-list-item`);
      const index = item?.parentElement ? Array.from(item.parentElement.children).indexOf(item) : -1;
      if (index >= 0 && options[index]?.[OPTION_KEY] === arrowed[OPTION_KEY]) {
        onChoose(arrowed);
      }
    };
    popupContainer.addEventListener('click', handleClick, true);
    return () => popupContainer.removeEventListener('click', handleClick, true);
  });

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

  return (
    <div
      ref={setFieldContainer}
      className="nhsn-link__ds-select-field"
      onClickCapture={event => {
        if ((event.target as Element).closest(COMBOBOX_CLEAR_SELECTOR)) {
          search('');
        }
      }}
      onKeyDownCapture={event => {
        if (!open && !disabled && !event.altKey && COMBOBOX_OPEN_KEYS.includes(event.key)) {
          event.preventDefault();
          event.stopPropagation();
          setOpen(true);
          setArrowed(null);
          search('');
          return;
        }
        if (event.key === 'Enter' && arrowed) {
          event.preventDefault();
          event.stopPropagation();
          onChoose(arrowed);
        }
      }}
    >
      <FieldFrame id={id} label={label} required={required} hideLabel={hideLabel} hint={hint} error={error}>
        <ComboBox
          id={id}
          className="nhsn-link__ds-select"
          textField={OPTION_TEXT}
          dataItemKey={OPTION_KEY}
          data={data}
          value={arrowed ?? value}
          required={required}
          disabled={disabled}
          valid={!error}
          inputAttributes={{'aria-invalid': Boolean(error) || undefined}}
          placeholder={placeholder}
          loading={loading}
          filterable
          filter={typed !== '' ? typed : (value?.[OPTION_TEXT] ?? '')}
          listNoDataRender={() => (
            <div className="nhsn-link__ds-typeahead-nodata" role="status">
              {noOptionsText}
            </div>
          )}
          ariaLabelledBy={`${id}${FIELD_ID_SUFFIX.LABEL}`}
          ariaDescribedBy={fieldDescribedBy(id, {hint, error})}
          popupSettings={popupContainer ? {appendTo: popupContainer, popupClass: `nhsn-link__ds-select-popup nhsn-link__ds-typeahead-popup ${popupMarker}`} : undefined}
          focusedItemIndex={items => {
            const moved = arrowed ? items.findIndex((item: Option) => item[OPTION_KEY] === arrowed[OPTION_KEY]) : -1;
            return moved >= 0 ? moved : items.length > 0 ? 0 : -1;
          }}
          onFilterChange={event => {
            const text = event.filter?.value ?? '';
            const emptied = text === '' && event.syntheticEvent?.type === 'change';
            if (text === '' && !emptied) {
              return;
            }
            setArrowed(null);
            search(text);
            if (emptied && value) {
              onChange(null);
            }
          }}
          opened={open}
          onClose={() => setOpen(false)}
          onOpen={() => {
            setOpen(true);
            setArrowed(null);
            search('');
          }}
          onChange={event => {
            const chosen = (event.value as Option | null) ?? null;
            const kind = event.syntheticEvent?.type;
            if (chosen === null && kind !== undefined && kind !== 'click') {
              return;
            }
            if (kind === 'keydown') {
              if ((event.syntheticEvent as unknown as KeyboardEvent).key !== 'Enter') {
                setArrowed(chosen);
                return;
              }
              onChoose(chosen);
              return;
            }
            onChoose(chosen);
          }}
          onBlur={() => {
            setOpen(false);
            setArrowed(null);
            onBlur?.();
          }}
        />
      </FieldFrame>
    </div>
  );
}
