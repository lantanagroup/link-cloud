import {useEffect, useId, useRef} from 'react';
import type {KeyboardEvent, MouseEvent, ReactNode} from 'react';
import {LuX} from 'react-icons/lu';
import {Button} from './Button';
import {MODAL_SIZE_CLASS} from '../shared/appConstants';

export type ModalSize = 'sm' | 'md' | 'lg';

export interface ModalProps {
  open: boolean;
  /** Already translated. Names the dialog. */
  title: string;
  /** Already translated. */
  description?: string;
  /** sm 560 confirm · md 780 EHR · lg 1240 timeline and mapping. */
  size?: ModalSize;
  /** Already translated. Shows the default Cancel / confirm row; omit for a modal with no actions. */
  confirmLabel?: string;
  /** Already translated. Omit to hide Cancel. */
  cancelLabel?: string;
  /** Styles the confirm button as destructive. */
  danger?: boolean;
  /** Uses `role="alertdialog"`, for confirmations. */
  alert?: boolean;
  confirmDisabled?: boolean;
  closable?: boolean;
  /** Already translated. Names the × button. */
  closeLabel: string;
  /** Renders in flow instead of over the page; for documentation and tests. */
  inline?: boolean;
  /** Rendered above the title, for example a back link. */
  lead?: ReactNode;
  /** Replaces the default action row, for example for a custom set of buttons. */
  footer?: ReactNode;
  children?: ReactNode;
  onClose: () => void;
  onConfirm?: () => void;
}


const FOCUSABLE =
  'a[href], button:not([disabled]), textarea:not([disabled]), input:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])';

/**
 * Rendered where it is declared, not portalled: the embed build only styles
 * nodes inside the component's own subtree.
 */
export function Modal({
  open,
  title,
  description,
  size = 'sm',
  confirmLabel,
  cancelLabel,
  danger = true,
  alert = true,
  confirmDisabled = false,
  closable = true,
  closeLabel,
  inline = false,
  lead,
  footer,
  children,
  onClose,
  onConfirm
}: ModalProps) {
  const id = useId();
  const titleId = `${id}-title`;
  const descriptionId = `${id}-description`;
  const panelRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (!open || inline) {
      return;
    }
    const returnTo = document.activeElement as HTMLElement | null;
    const timer = window.setTimeout(() => panelRef.current?.focus(), 30);
    return () => {
      window.clearTimeout(timer);
      returnTo?.focus?.();
    };
  }, [open, inline]);

  if (!open) {
    return null;
  }

  function handleKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.key === 'Escape') {
      event.stopPropagation();
      onClose();
      return;
    }
    if (event.key !== 'Tab') {
      return;
    }
    const focusable = Array.from(panelRef.current?.querySelectorAll<HTMLElement>(FOCUSABLE) ?? []);
    if (focusable.length === 0) {
      event.preventDefault();
      return;
    }
    const first = focusable[0];
    const last = focusable[focusable.length - 1];
    const active = document.activeElement;
    if (event.shiftKey && (active === first || active === panelRef.current)) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && active === last) {
      event.preventDefault();
      first.focus();
    }
  }

  function handleScrimClick(event: MouseEvent<HTMLDivElement>) {
    if (!inline && event.target === event.currentTarget) {
      onClose();
    }
  }

  const hasActions = Boolean(confirmLabel);

  return (
    <div
      className={`nhsn-link__ds-modal ${inline ? 'nhsn-link__ds-modal--inline' : 'nhsn-link__ds-modal--fixed'}`}
      onClick={handleScrimClick}
      onKeyDown={handleKeyDown}>
      <div
        ref={panelRef}
        role={alert ? 'alertdialog' : 'dialog'}
        aria-modal="true"
        aria-labelledby={titleId}
        aria-describedby={description ? descriptionId : undefined}
        tabIndex={-1}
        className={`nhsn-link__ds-modal-panel ${MODAL_SIZE_CLASS[size]}`}>
        {closable && (
          <button type="button" className="nhsn-link__ds-modal-close" aria-label={closeLabel} onClick={onClose}>
            <LuX size={20} aria-hidden="true" focusable="false" />
          </button>
        )}
        {lead && <div className="nhsn-link__ds-modal-lead">{lead}</div>}
        <h2 id={titleId} className="nhsn-link__ds-modal-title">
          {title}
        </h2>
        {description && (
          <p id={descriptionId} className="nhsn-link__ds-modal-description">
            {description}
          </p>
        )}
        {children && <div className="nhsn-link__ds-modal-content">{children}</div>}
        {(footer || hasActions) && (
          <div className="nhsn-link__ds-modal-actions">
            {footer ?? (
              <>
                {cancelLabel && (
                  <Button variant="outline" size="md" label={cancelLabel} iconRight={null} onClick={onClose} />
                )}
                <Button
                  variant={danger ? 'danger' : 'primary'}
                  size="md"
                  label={confirmLabel ?? ''}
                  iconRight={null}
                  disabled={confirmDisabled}
                  onClick={onConfirm}
                />
              </>
            )}
          </div>
        )}
      </div>
    </div>
  );
}
