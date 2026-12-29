import {forwardRef, useId, type ReactNode} from 'react';
import {Chip, type TaskStatus} from '../../../fields';

export interface SummaryCardProps {
  title: string;
  overline?: string;
  status?: {status: TaskStatus; label: string};
  locked?: boolean;
  action?: ReactNode;
  children: ReactNode;
}

export const SummaryCard = forwardRef<HTMLElement, SummaryCardProps>(function SummaryCard(
  {title, overline, status, locked = false, action, children},
  ref
) {
  const headingId = useId();

  return (
    <section
      ref={ref}
      tabIndex={-1}
      aria-labelledby={headingId}
      className={locked ? 'nhsn-link__summary-card nhsn-link__summary-card--locked' : 'nhsn-link__summary-card'}>
      <div className="nhsn-link__summary-card-head">
        <div className="nhsn-link__summary-card-heading">
          {overline && <p className="nhsn-link__summary-overline">{overline}</p>}
          <h2 id={headingId} className="nhsn-link__summary-card-title nhsn-link__truncate" title={title}>
            {title}
          </h2>
        </div>
        {status && <Chip label={status.label} status={status.status} />}
        {action && <div className="nhsn-link__summary-card-action">{action}</div>}
      </div>
      {children}
    </section>
  );
});
