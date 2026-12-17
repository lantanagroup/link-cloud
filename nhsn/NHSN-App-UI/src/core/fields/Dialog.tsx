import {useEffect, useId, useRef} from 'react';
import type {KeyboardEvent, ReactNode} from 'react';
import {Button} from './Button';
import {DIALOG_FOCUSABLE, DIALOG_PLACEMENT_CLASS, ICON_NAME} from './fieldConstants';
import {BUTTON_SIZE, BUTTON_VARIANT, DIALOG_PLACEMENT, KEYBOARD_KEY} from '../shared/appConstants';
import '../nhsn-tokens.css';

export type DialogPlacement = (typeof DIALOG_PLACEMENT)[keyof typeof DIALOG_PLACEMENT];

/** The design's Dialog: a fixed header and footer around a body that scrolls on its own. */
export interface DialogProps {
  open: boolean;
  /** Already translated. Names the dialog. */
  title: string;
  /** Already translated. The visible text of the close button, for example "Close". */
  closeLabel: string;
  /** `side` is the Help panel: full height at the right edge. */
  placement?: DialogPlacement;
  /** Actions pinned under the body. */
  footer?: ReactNode;
  children: ReactNode;
  onClose: () => void;
}

/**
 * Rendered where it is declared, not portalled: the embed build only styles
 * nodes inside the component's own subtree.
 */
export function Dialog({
  open,
  title,
  closeLabel,
  placement = DIALOG_PLACEMENT.CENTER,
  footer,
  children,
  onClose
}: DialogProps) {
  const titleId = useId();
  const panelRef = useRef<HTMLDivElement | null>(null);
  const titleRef = useRef<HTMLHeadingElement | null>(null);

  useEffect(() => {
    if (!open) {
      return;
    }
    const opener = document.activeElement as HTMLElement | null;
    titleRef.current?.focus();
    return () => opener?.focus?.();
  }, [open]);

  if (!open) {
    return null;
  }

  function handleKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.key === KEYBOARD_KEY.ESCAPE) {
      event.stopPropagation();
      onClose();
      return;
    }
    if (event.key !== KEYBOARD_KEY.TAB) {
      return;
    }
    const focusable = Array.from(panelRef.current?.querySelectorAll<HTMLElement>(DIALOG_FOCUSABLE) ?? []);
    if (focusable.length === 0) {
      event.preventDefault();
      return;
    }
    const first = focusable[0];
    const last = focusable[focusable.length - 1];
    const active = document.activeElement;
    if (event.shiftKey && (active === first || active === titleRef.current)) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && active === last) {
      event.preventDefault();
      first.focus();
    }
  }

  return (
    <div className="nhsn-link__ds-dialog" onKeyDown={handleKeyDown}>
      <div className="nhsn-link__ds-dialog-scrim" aria-hidden="true" onClick={onClose} />
      <div
        ref={panelRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        className={`nhsn-link__ds-dialog-panel${DIALOG_PLACEMENT_CLASS[placement]}`}>
        <div className="nhsn-link__ds-dialog-head">
          <h2 ref={titleRef} id={titleId} className="nhsn-link__ds-dialog-title" tabIndex={-1}>
            {title}
          </h2>
          <Button
            label={closeLabel}
            variant={BUTTON_VARIANT.TERTIARY}
            size={BUTTON_SIZE.SM}
            iconLeft={ICON_NAME.CLOSE}
            iconRight={null}
            onClick={onClose}
          />
        </div>
        <div className="nhsn-link__ds-dialog-body">{children}</div>
        {footer && <div className="nhsn-link__ds-dialog-footer">{footer}</div>}
      </div>
    </div>
  );
}
