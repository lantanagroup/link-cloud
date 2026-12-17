import type {MouseEvent} from 'react';
import {LuCheck, LuX} from 'react-icons/lu';
import {PILL_VARIANT_CLASS} from '../shared/appConstants';

export type PillVariant = 'chip' | 'range' | 'tag';

export interface PillProps {
  /** Already translated. */
  label: string;
  /** chip = measure toggle; range = Admit/Discharge pill with a count; tag = removable selection. */
  variant?: PillVariant;
  /** For `chip` and `range`; a `tag` is always a selection. */
  selected?: boolean;
  count?: number;
  disabled?: boolean;
  /** Already translated. Shown as the tooltip while disabled. */
  disabledReason?: string;
  /** Already translated, for example "Remove 1234". Names a `tag` button, whose click removes it. */
  removeLabel?: string;
  onClick?: (event: MouseEvent<HTMLButtonElement>) => void;
}


export function Pill({
  label,
  variant = 'chip',
  selected = true,
  count,
  disabled = false,
  disabledReason,
  removeLabel,
  onClick
}: PillProps) {
  const isTag = variant === 'tag';

  return (
    <button
      type="button"
      className={`nhsn-link__ds-pill ${PILL_VARIANT_CLASS[variant]}${selected ? ' nhsn-link__ds-pill--selected' : ''}${disabled ? ' nhsn-link__ds-pill--disabled' : ''}`}
      aria-pressed={isTag ? undefined : selected}
      aria-label={isTag ? removeLabel : undefined}
      disabled={disabled}
      title={disabled ? disabledReason : undefined}
      onClick={onClick}>
      {variant === 'chip' && selected && <LuCheck size={13} aria-hidden="true" focusable="false" />}
      <span>{label}</span>
      {count !== undefined && <span className="nhsn-link__ds-pill-count">{count}</span>}
      {isTag && <LuX size={14} aria-hidden="true" focusable="false" />}
    </button>
  );
}
