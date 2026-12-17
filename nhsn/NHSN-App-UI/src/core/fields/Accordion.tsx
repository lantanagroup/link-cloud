import type {ReactNode} from 'react';
import {Button} from './Button';
import {ICON_NAME} from './fieldConstants';
import {BUTTON_SIZE, BUTTON_VARIANT} from '../shared/appConstants';
import '../nhsn-tokens.css';

export interface AccordionAction {
  /** Already translated, for example "Go to Map Location Codes (HSLOC)". */
  label: string;
  onClick: () => void;
}

export interface AccordionItem {
  /** Already translated. The row's always-visible heading; also its key. */
  title: string;
  content: ReactNode;
  /** A "Go to …" button under the content. */
  action?: AccordionAction;
}

export interface AccordionProps {
  items: AccordionItem[];
}

/** The design's Accordion: rows with a chevron on the left that open to show their content. */
export function Accordion({items}: AccordionProps) {
  return (
    <div>
      {items.map(item => (
        <details key={item.title} className="nhsn-link__ds-accordion-item">
          <summary className="nhsn-link__ds-accordion-summary">{item.title}</summary>
          <div className="nhsn-link__ds-accordion-content">
            {item.content}
            {item.action && (
              <div>
                <Button
                  label={item.action.label}
                  variant={BUTTON_VARIANT.TERTIARY}
                  size={BUTTON_SIZE.SM}
                  iconLeft={ICON_NAME.ARROW_RIGHT}
                  iconRight={null}
                  onClick={item.action.onClick}
                />
              </div>
            )}
          </div>
        </details>
      ))}
    </div>
  );
}
