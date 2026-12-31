import {cloneElement, useEffect, useId, useMemo, useState} from 'react';
import type {ReactNode} from 'react';
import {DropDownList} from '@progress/kendo-react-dropdowns';
import {FieldFrame, fieldDescribedBy} from './layout';
import type {FieldNote, Option} from '../shared/appConstants';
import {
  DROPDOWN_OPEN_KEYS,
  FIELD_ID_SUFFIX,
  OPTION_KEY,
  OPTION_TEXT,
  SELECT_POPUP_CLASS,
  SELECT_POPUP_MARKER_PREFIX,
  SELECT_POPUP_MARKER_STRIP,
  SELECT_POPUP_ROOT_SELECTOR
} from '../shared/appConstants';
import {useHighlightedChoice} from './useHighlightedChoice';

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
  const popupMarker = `${SELECT_POPUP_MARKER_PREFIX}${generatedId.replace(SELECT_POPUP_MARKER_STRIP, '')}`;
  const [open, setOpen] = useState(false);
  const selected = options.find(option => option.value === value) ?? null;
  const {highlighted, setHighlighted, choose} = useHighlightedChoice({
    container: popupContainer,
    marker: popupMarker,
    items: options,
    onChoose: option => {
      if (option && option.value !== '' && option.value !== value) {
        onChange(option.value as T);
      }
    }
  });
  const close = () => {
    setOpen(false);
    setHighlighted(null);
  };

  useEffect(() => {
    const control = field?.querySelector('[role="combobox"]');
    if (error) {
      control?.setAttribute('aria-invalid', 'true');
    } else {
      control?.removeAttribute('aria-invalid');
    }
  }, [field, error]);

  const shared = {
    id,
    className: 'nhsn-link__ds-select',
    textField: OPTION_TEXT,
    dataItemKey: OPTION_KEY,
    value: highlighted ?? selected,
    required,
    disabled,
    valid: !error,
    ariaLabelledBy: `${id}${FIELD_ID_SUFFIX.LABEL}`,
    ariaDescribedBy: fieldDescribedBy(id, {hint, error, note}),
    popupSettings: popupContainer ? {appendTo: popupContainer, popupClass: `${SELECT_POPUP_CLASS} ${popupMarker}`} : undefined,
    onBlur: () => {
      close();
      onBlur?.();
    }
  };

  return (
    <div
      ref={setField}
      className="nhsn-link__ds-select-field"
      onKeyDownCapture={event => {
        if (!open && !disabled && !event.altKey && DROPDOWN_OPEN_KEYS.includes(event.key)) {
          event.preventDefault();
          event.stopPropagation();
          setOpen(true);
        } else if (event.key === 'Enter' && highlighted) {
          event.preventDefault();
          event.stopPropagation();
          choose(highlighted);
          close();
        }
      }}
    >
      <FieldFrame id={id} label={label} required={required} hideLabel={hideLabel} info={info} hint={hint} error={error} note={note}>
        <DropDownList
          {...shared}
          data={options}
          valueRender={(element, item) => (item ? element : cloneElement(element, {}, placeholder))}
          opened={open}
          onOpen={() => setOpen(true)}
          onClose={close}
          onChange={event => {
            const option = event.value as Option | null;
            const source = event.syntheticEvent as unknown as KeyboardEvent | undefined;
            if (source?.type === 'keydown' && source.key !== 'Enter') {
              setHighlighted(option);
              return;
            }
            choose(option);
          }}
        />
      </FieldFrame>
    </div>
  );
}
