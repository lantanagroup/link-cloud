import {useId, useRef} from 'react';
import type {KeyboardEvent, ReactNode} from 'react';
import './Tabs.css';

export interface TabItem<T extends string> {
  id: T;
  /** Already translated. */
  label: string;
  /** Shown after the label when known. */
  count?: number;
}

export interface TabsProps<T extends string> {
  /** Already translated. Names the tab list. */
  ariaLabel: string;
  tabs: Array<TabItem<T>>;
  activeTab: T;
  onTabChange: (tab: T) => void;
  /** Vertical puts the tabs in a column beside the panel, moved with Up and Down. */
  orientation?: 'horizontal' | 'vertical';
  /** Extra class on the outer element, for a screen that sets the tab list's margins. */
  className?: string;
  children: ReactNode;
}

/** A tab strip with the panel under it, with arrow, Home and End key navigation. */
export function Tabs<T extends string>({ariaLabel, tabs, activeTab, onTabChange, orientation = 'horizontal', className, children}: TabsProps<T>) {
  const id = useId();
  const tabRefs = useRef<Array<HTMLButtonElement | null>>([]);
  const panelId = `${id}-panel`;

  function handleKeyDown(event: KeyboardEvent<HTMLButtonElement>, index: number) {
    const last = tabs.length - 1;
    const [nextKey, previousKey] = orientation === 'vertical' ? ['ArrowDown', 'ArrowUp'] : ['ArrowRight', 'ArrowLeft'];
    const targets: Record<string, number> = {
      [nextKey]: index === last ? 0 : index + 1,
      [previousKey]: index === 0 ? last : index - 1,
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
    <div className={`nhsn-link__ds-tabs${orientation === 'vertical' ? ' nhsn-link__ds-tabs--vertical' : ''}${className ? ` ${className}` : ''}`}>
      <div role="tablist" aria-label={ariaLabel} aria-orientation={orientation} className="nhsn-link__ds-tablist">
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
              className={`nhsn-link__ds-tab${selected ? ' nhsn-link__ds-tab--selected' : ''}`}
              onClick={() => onTabChange(tab.id)}
              onKeyDown={event => handleKeyDown(event, index)}>
              {tab.label}
              {tab.count !== undefined && (
                <>
                  {' '}
                  <span className="nhsn-link__ds-tab-count">{tab.count}</span>
                </>
              )}
            </button>
          );
        })}
      </div>
      <div role="tabpanel" id={panelId} aria-labelledby={`${id}-tab-${activeTab}`} className="nhsn-link__ds-tabpanel">
        {children}
      </div>
    </div>
  );
}
