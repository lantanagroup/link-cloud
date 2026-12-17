import {useEffect, useId, useRef, useState} from 'react';
import type {KeyboardEvent, ReactNode} from 'react';
import {LuArrowUpRight, LuChevronDown, LuChevronUp, LuX} from 'react-icons/lu';
import {BUTTON_SIZE, BUTTON_VARIANT} from '../shared/appConstants';
import {Button} from './Button';
import {Link} from './Link';

export interface DrawerFaq {
  /** Already translated question; also the list key. */
  q: string;
  /** Already translated answer. */
  a: string;
}

export interface DrawerProps {
  /** Closed hides the panel from sight, keyboard and screen readers. Sliding is owned by the page. */
  open?: boolean;
  /** Already translated. Names the panel. */
  ariaLabel: string;
  /** Already translated. A heading above the tabs; omit for none. */
  title?: string;
  /** Already translated, for example "Close". Shown beside the title when `onClose` is set. */
  closeLabel?: string;
  /** Adds the Close button, a scrim that closes on click, and Escape to close. */
  onClose?: () => void;
  /** Already translated; the first tab shows the FAQs unless `children` replace them. */
  tabs: string[];
  activeTab: string;
  onTabChange: (tab: string) => void;
  faqs?: DrawerFaq[];
  /** Already translated, for example "Submit a NHSN ServiceNow ticket". Omit for no footer link. */
  footerLabel?: string;
  onFooter?: () => void;
  /** Fills its container instead of docking to the right edge; for documentation and tests. */
  inline?: boolean;
  /** Only with `inline`; the docked drawer is full height. */
  height?: string | number;
  /** Replaces the FAQ list for other tabs or views. */
  children?: ReactNode;
}

export interface DrawerFaqListProps {
  faqs: DrawerFaq[];
  /** Index of the row that starts open; -1 for none. */
  initialOpen?: number;
}

/** The accordion the Drawer shows on its first tab; exported for a view that places FAQs among other content. */
export function DrawerFaqList({faqs, initialOpen = 0}: DrawerFaqListProps) {
  const id = useId();
  const [openFaq, setOpenFaq] = useState(initialOpen);

  return (
    <>
      {faqs.map((faq, index) => {
        const expanded = openFaq === index;
        const Chevron = expanded ? LuChevronUp : LuChevronDown;
        const answerId = `${id}-faq-${index}`;
        return (
          <div key={faq.q} className="nhsn-link__ds-drawer-faq">
            <button
              type="button"
              className="nhsn-link__ds-drawer-faq-question"
              aria-expanded={expanded}
              aria-controls={answerId}
              onClick={() => setOpenFaq(expanded ? -1 : index)}>
              {faq.q}
              <Chevron size={18} aria-hidden="true" focusable="false" />
            </button>
            {expanded && (
              <p id={answerId} className="nhsn-link__ds-drawer-faq-answer">
                {faq.a}
              </p>
            )}
          </div>
        );
      })}
    </>
  );
}

export function Drawer({
  open = true,
  ariaLabel,
  title,
  closeLabel,
  onClose,
  tabs,
  activeTab,
  onTabChange,
  faqs = [],
  footerLabel,
  onFooter,
  inline = false,
  height = inline ? '560px' : undefined,
  children
}: DrawerProps) {
  const id = useId();
  const titleRef = useRef<HTMLHeadingElement | null>(null);
  const docked = !inline;

  useEffect(() => {
    if (!open || !onClose) {
      return;
    }
    const opener = document.activeElement as HTMLElement | null;
    titleRef.current?.focus();
    return () => opener?.focus?.();
  }, [open, onClose]);

  function handlePanelKeyDown(event: KeyboardEvent<HTMLElement>) {
    if (event.key === 'Escape' && onClose) {
      event.stopPropagation();
      onClose();
    }
  }

  const tabRefs = useRef<Array<HTMLButtonElement | null>>([]);
  const active = activeTab;
  const showFaqs = !children && active === tabs[0];
  const panelId = `${id}-panel`;

  function handleTabKeyDown(event: KeyboardEvent<HTMLButtonElement>, index: number) {
    const last = tabs.length - 1;
    const target =
      event.key === 'ArrowRight'
        ? index === last
          ? 0
          : index + 1
        : event.key === 'ArrowLeft'
          ? index === 0
            ? last
            : index - 1
          : event.key === 'Home'
            ? 0
            : event.key === 'End'
              ? last
              : -1;
    if (target < 0) {
      return;
    }
    event.preventDefault();
    onTabChange(tabs[target]);
    tabRefs.current[target]?.focus();
  }

  return (
    <>
      {docked && onClose && open && <div className="nhsn-link__ds-drawer-scrim" aria-hidden="true" onClick={onClose} />}
      <aside
        role="dialog"
        aria-label={ariaLabel}
        onKeyDown={handlePanelKeyDown}
        aria-hidden={!open}
        {...(open ? {} : {inert: ''})}
        className={`nhsn-link__ds-drawer${inline ? ' nhsn-link__ds-drawer--inline' : ' nhsn-link__ds-drawer--docked'}${!open ? ' nhsn-link__ds-drawer--closed' : ''}`}
        style={height === undefined ? undefined : {height}}>
        {title && (
          <div className="nhsn-link__ds-drawer-head">
            <h2 ref={titleRef} className="nhsn-link__ds-drawer-title" tabIndex={-1}>
              {title}
            </h2>
            {onClose && closeLabel && (
              <Button
                variant={BUTTON_VARIANT.TERTIARY}
                size={BUTTON_SIZE.SM}
                iconLeft={LuX}
                iconRight={null}
                label={closeLabel}
                onClick={onClose}
              />
            )}
          </div>
        )}
        <div role="tablist" aria-label={ariaLabel} className="nhsn-link__ds-drawer-tabs">
          {tabs.map((tab, index) => {
            const selected = tab === active;
            return (
              <button
                key={tab}
                ref={element => {
                  tabRefs.current[index] = element;
                }}
                type="button"
                role="tab"
                id={`${id}-tab-${index}`}
                aria-selected={selected}
                aria-controls={panelId}
                tabIndex={selected ? 0 : -1}
                className={`nhsn-link__ds-drawer-tab${selected ? ' nhsn-link__ds-drawer-tab--selected' : ''}`}
                onClick={() => onTabChange(tab)}
                onKeyDown={event => handleTabKeyDown(event, index)}>
                {tab}
              </button>
            );
          })}
        </div>
        <div
          role="tabpanel"
          id={panelId}
          aria-labelledby={`${id}-tab-${Math.max(0, tabs.indexOf(active))}`}
          className="nhsn-link__ds-drawer-body">
          {children}
          {showFaqs && <DrawerFaqList faqs={faqs} />}
        </div>
        {footerLabel && (
          <div className="nhsn-link__ds-drawer-footer">
            <Link label={footerLabel} icon={LuArrowUpRight} onClick={onFooter} />
          </div>
        )}
      </aside>
    </>
  );
}
