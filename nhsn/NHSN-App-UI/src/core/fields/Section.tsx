import {useId} from 'react';
import type {ReactNode} from 'react';
import {RequiredMark} from './layout';

export interface SectionProps {
  /** Already translated, above the heading, for example "Additional code system". */
  overline?: string;
  /** Already translated. */
  title: string;
  /** Already translated, under the heading. */
  description?: string;
  /** Adds the red asterisk to the heading. */
  required?: boolean;
  /** Right after the heading: a Tooltip or a "Learn more" Link. */
  info?: ReactNode;
  /** On the right of the heading, for example "View HSLOC Reference Table". */
  action?: ReactNode;
  children: ReactNode;
}

/** The white card that groups one part of a task page: heading, description, then its fields. */
export function Section({overline, title, description, required, info, action, children}: SectionProps) {
  const headingId = useId();

  return (
    <section className="nhsn-link__ds-section" aria-labelledby={headingId}>
      <header className="nhsn-link__ds-section-header">
        {overline && <p className="nhsn-link__ds-section-overline">{overline}</p>}
        <div className="nhsn-link__ds-section-heading-row">
          <h2 id={headingId} className="nhsn-link__ds-section-title">
            {title}
            {required && <RequiredMark />}
          </h2>
          {info}
          {action && <div className="nhsn-link__ds-section-action">{action}</div>}
        </div>
        {description && <p className="nhsn-link__ds-section-description">{description}</p>}
      </header>
      {children}
    </section>
  );
}
