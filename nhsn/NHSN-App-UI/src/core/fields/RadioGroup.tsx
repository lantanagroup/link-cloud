import {useId} from 'react';
import type {ReactNode} from 'react';
import {RadioButton} from '@progress/kendo-react-inputs';
import {GroupFrame} from './layout';
import type {FieldNote, Option, RadioGroupVariant} from '../shared/appConstants';
import {RADIO_GROUP_VARIANT, FIELD_ID_SUFFIX, ID_SEPARATOR, RADIO_GROUP_VARIANT_CLASS} from '../shared/appConstants';

export interface RadioOption extends Option {
  /** Already translated. A second line, shown on `cards` only. */
  description?: string;
  disabled?: boolean;
}

export interface RadioGroupProps {
  /** Already translated. The question, which names the group. */
  legend: string;
  options: RadioOption[];
  /** `null` while unanswered; there is no default answer. */
  value: string | null;
  onChange: (value: string) => void;
  /** `segmented` is the Yes / No bar; `cards` are option cards with a second line. */
  variant?: RadioGroupVariant;
  required?: boolean;
  hint?: string;
  /** Already resolved by the caller, which owns validation timing. */
  error?: string;
  note?: FieldNote;
  /** A Tooltip shown beside the legend. */
  info?: ReactNode;
  disabled?: boolean;
}

/** The design's single choice (Yes / No, option cards), as native radios on the Kendo RadioButton. Arrow keys move between options. */
export function RadioGroup({
  legend,
  options,
  value,
  onChange,
  variant = RADIO_GROUP_VARIANT.SEGMENTED,
  required = true,
  hint,
  error,
  note,
  info,
  disabled = false
}: RadioGroupProps) {
  const id = useId();

  return (
    <GroupFrame id={id} legend={legend} required={required} info={info} hint={hint} error={error} note={note}>
      <div className={`nhsn-link__ds-radio-group ${RADIO_GROUP_VARIANT_CLASS[variant]}${error ? ' nhsn-link__ds-radio-group--error' : ''}`}>
        {options.map((option, index) => {
          const optionId = `${id}${ID_SEPARATOR}${index}`;
          const showDescription = variant === RADIO_GROUP_VARIANT.CARDS && Boolean(option.description);
          return (
            <div key={option.value} className="nhsn-link__ds-radio-option">
              <RadioButton
                id={optionId}
                name={id}
                value={option.value}
                label={option.label}
                checked={option.value === value}
                required={required}
                disabled={disabled || option.disabled}
                ariaDescribedBy={showDescription ? `${optionId}${FIELD_ID_SUFFIX.HINT}` : undefined}
                onChange={() => onChange(option.value)}
              />
              {showDescription && (
                <span id={`${optionId}${FIELD_ID_SUFFIX.HINT}`} className="nhsn-link__ds-radio-description">
                  {option.description}
                </span>
              )}
            </div>
          );
        })}
      </div>
    </GroupFrame>
  );
}
