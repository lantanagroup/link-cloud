import {useId, useRef} from 'react';
import type {KeyboardEvent, ReactNode} from 'react';
import type {HelpTab} from '../shared/types';

export interface HelpTabsProps {
  /** Already translated. Names the tab list. */
  ariaLabel: string;
  /** Labels already translated. */
  tabs: Array<{id: HelpTab; label: string}>;
  activeTab: HelpTab;
  onTabChange: (tab: HelpTab) => void;
  children: ReactNode;
}

/** The Help panel's tab strip and the panel under it, with arrow, Home and End key navigation. */
export function HelpTabs({ariaLabel, tabs, activeTab, onTabChange, children}: HelpTabsProps) {
  const id = useId();
  const tabRefs = useRef<Array<HTMLButtonElement | null>>([]);
  const panelId = `${id}-panel`;

  function handleKeyDown(event: KeyboardEvent<HTMLButtonElement>, index: number) {
    const last = tabs.length - 1;
    const targets: Record<string, number> = {
      ArrowRight: index === last ? 0 : index + 1,
      ArrowLeft: index === 0 ? last : index - 1,
      Home: 0,
      End: last
    };
    const target = targets[event.key];
    if (target === undefined) {
      return;
    }
    event.preventDefault();
    onTabChange(tabs[target].id);
    tabRefs.current[target]?.focus();
  }

  return (
    <div className="nhsn-link__help-panel">
      <div role="tablist" aria-label={ariaLabel} className="nhsn-link__help-tablist">
        {tabs.map((tab, index) => {
          const selected = tab.id === activeTab;
          return (
            <button
              key={tab.id}
              ref={element => {
                tabRefs.current[index] = element;
              }}
              type="button"
              role="tab"
              id={`${id}-tab-${tab.id}`}
              aria-selected={selected}
              aria-controls={panelId}
              tabIndex={selected ? 0 : -1}
              className={`nhsn-link__help-tab${selected ? ' nhsn-link__help-tab--selected' : ''}`}
              onClick={() => onTabChange(tab.id)}
              onKeyDown={event => handleKeyDown(event, index)}>
              {tab.label}
            </button>
          );
        })}
      </div>
      <div role="tabpanel" id={panelId} aria-labelledby={`${id}-tab-${activeTab}`} className="nhsn-link__help-tabpanel">
        {children}
      </div>
    </div>
  );
}
