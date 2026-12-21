import {useId, useState} from 'react';
import type {KeyboardEvent} from 'react';
import {Button} from './Button';
import {BUTTON_KIND, ICON_NAME, KEYBOARD_KEY, TOOLTIP_ICON_SIZE} from '../shared/appConstants';

export interface TooltipProps {
  /** Already translated. Names the ⓘ button, for example "More about Facility time zone". */
  label: string;
  /** Already translated. */
  text: string;
}

/**
 * The design's ⓘ tip beside a label. It opens on hover, focus or a press, stays while the
 * pointer is over it, and Escape closes it (WCAG 1.4.13).
 */
export function Tooltip({label, text}: TooltipProps) {
  const id = useId();
  const [open, setOpen] = useState(false);
  const [pinned, setPinned] = useState(false);

  function close() {
    setOpen(false);
    setPinned(false);
  }

  function handleKeyDown(event: KeyboardEvent<HTMLSpanElement>) {
    if (event.key === KEYBOARD_KEY.ESCAPE && open) {
      event.stopPropagation();
      close();
    }
  }

  return (
    <span
      className="nhsn-link__ds-tooltip"
      onMouseEnter={() => setOpen(true)}
      onMouseLeave={() => setOpen(pinned)}
      onFocus={() => setOpen(true)}
      onBlur={close}
      onKeyDown={handleKeyDown}>
      <Button
        kind={BUTTON_KIND.ICON}
        icon={ICON_NAME.INFO}
        iconSize={TOOLTIP_ICON_SIZE}
        label={label}
        ariaDescribedBy={id}
        ariaExpanded={open}
        onClick={() => {
          setPinned(!pinned);
          setOpen(!pinned);
        }}
      />
      <span id={id} role="tooltip" className="nhsn-link__ds-tooltip-bubble" hidden={!open}>
        {text}
      </span>
    </span>
  );
}
