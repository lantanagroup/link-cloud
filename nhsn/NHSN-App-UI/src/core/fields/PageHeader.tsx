import {useId, useState} from 'react';
import type {ReactNode} from 'react';
import {Chip} from './Chip';
import {Icon} from './Icon';
import type {TaskStatus} from '../shared/appConstants';
import {ICON_NAME, PAGE_HEADER_ICON_SIZE} from '../shared/appConstants';

export interface PageHeaderCrumbs {
  /** Already translated. Names the breadcrumb navigation. */
  ariaLabel: string;
  /** The trail, ending with the current page, which has no `onClick`. */
  items: Array<{label: string; onClick?: () => void}>;
}

export interface PageHeaderProps {
  /** Already translated. The page's one `h1`. */
  title: string;
  /** The Summary page: "Home / Configuration summary". */
  crumbs?: PageHeaderCrumbs;
  /** Top right of a task page: Download worksheet and Upload worksheet. */
  worksheetActions?: ReactNode;
  /** Already translated overline above the title, for example "STEP 2 · MAPPING AND CONFIGURATION". */
  overline?: string;
  /** The task's state, shown as a Chip beside the title. */
  status?: {status: TaskStatus; label: string};
  /** Already translated. */
  description?: string;
  /** Beside the title and description, aligned to their foot, such as the Dashboard's progress. */
  aside?: ReactNode;
  /** The "What finishes this task" disclosure. */
  finish?: {label: string; content: ReactNode};
  /** Shown in the disclosure's row, before its toggle, for example who does the task. */
  children?: ReactNode;
}

export function PageHeader({
  title,
  crumbs,
  worksheetActions,
  overline,
  status,
  description,
  aside,
  finish,
  children
}: PageHeaderProps) {
  const finishId = useId();
  const [finishOpen, setFinishOpen] = useState(false);
  const heading = (
    <>
      <div className="nhsn-link__ds-page-header-title-row">
        <h1 className="nhsn-link__ds-page-header-title">{title}</h1>
        {status && <Chip label={status.label} status={status.status} />}
      </div>
      {description && <p className="nhsn-link__ds-page-header-description">{description}</p>}
    </>
  );

  return (
    <header className="nhsn-link__ds-page-header">
      {crumbs && (
        <nav aria-label={crumbs.ariaLabel}>
          <ol className="nhsn-link__ds-page-header-crumbs">
            {crumbs.items.map(item => (
              <li key={item.label}>
                {item.onClick ? (
                  <button type="button" className="nhsn-link__ds-page-header-back" onClick={item.onClick}>
                    {item.label}
                  </button>
                ) : (
                  <span aria-current="page">{item.label}</span>
                )}
              </li>
            ))}
          </ol>
        </nav>
      )}
      {(overline || worksheetActions) && (
        <div className="nhsn-link__ds-page-header-overline-row">
          {overline && <p className="nhsn-link__ds-page-header-overline">{overline}</p>}
          {worksheetActions && <div className="nhsn-link__ds-page-header-worksheets">{worksheetActions}</div>}
        </div>
      )}
      {aside ? (
        <div className="nhsn-link__ds-page-header-main">
          <div className="nhsn-link__ds-page-header-heading">{heading}</div>
          {aside}
        </div>
      ) : (
        heading
      )}
      {(finish || children) && (
        <div className="nhsn-link__ds-page-header-finish">
          <div className="nhsn-link__ds-page-header-finish-row">
            {children}
            {finish && (
              <button
                type="button"
                className="nhsn-link__ds-page-header-finish-toggle"
                aria-expanded={finishOpen}
                aria-controls={finishId}
                onClick={() => setFinishOpen(!finishOpen)}>
                <Icon name={ICON_NAME.FLAG} size={PAGE_HEADER_ICON_SIZE} />
                {finish.label}
              </button>
            )}
          </div>
          {finish && (
            <div id={finishId} className="nhsn-link__ds-page-header-finish-body" hidden={!finishOpen}>
              {finish.content}
            </div>
          )}
        </div>
      )}
    </header>
  );
}
