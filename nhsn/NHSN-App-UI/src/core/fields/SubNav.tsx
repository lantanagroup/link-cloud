import {Fragment} from 'react';
import {LuHouse, LuLoaderCircle, LuPencil} from 'react-icons/lu';

export interface SubNavTab {
  id: string | number;
  /** Already translated. */
  label: string;
  /** Step number, drawn in a circle. */
  n?: number;
  /** Draws the house icon; also implied by an id of `dashboard`. */
  dashboard?: boolean;
}

export interface SubNavSubtask {
  id: string;
  /** Already translated. */
  label: string;
  /** Not Available: muted, no hover. */
  na?: boolean;
  saving?: boolean;
}

export interface SubNavProps {
  /** Already translated. Names the navigation landmark. */
  ariaLabel: string;
  tabs: SubNavTab[];
  activeTab: string | number;
  subtasks?: SubNavSubtask[];
  activeSubtask?: string;
  /** Already translated, for example "Facility Name:". */
  facilityLabel: string;
  facilityName: string;
  /** Already translated, for example "EHR System:". */
  ehrLabel: string;
  ehr: string;
  /** Already translated. Names the pencil button, for example "Change EHR system". */
  changeEhrLabel: string;
  /** Already translated. Announced for the tab or sub-task being saved. */
  savingLabel: string;
  /** Shows a spinner on the tab being saved to. */
  savingTab?: string | number;
  sticky?: boolean;
  onTab?: (id: string | number) => void;
  onSubtask?: (id: string) => void;
  onEditFacility?: () => void;
  onEditEhr?: () => void;
}

export function SubNav({
  ariaLabel,
  tabs,
  activeTab,
  subtasks = [],
  activeSubtask,
  facilityLabel,
  facilityName,
  ehrLabel,
  ehr,
  changeEhrLabel,
  savingLabel,
  savingTab,
  sticky = true,
  onTab,
  onSubtask,
  onEditFacility,
  onEditEhr
}: SubNavProps) {
  return (
    <nav aria-label={ariaLabel} className={`nhsn-link__ds-subnav${!sticky ? ' nhsn-link__ds-subnav--static' : ''}`}>
      <div className="nhsn-link__ds-subnav-main">
        <div className="nhsn-link__ds-subnav-tabs">
          {tabs.map(tab => {
            const current = tab.id === activeTab;
            const saving = savingTab !== undefined && tab.id === savingTab;
            return (
              <button
                key={tab.id}
                type="button"
                className={`nhsn-link__ds-subnav-tab${current ? ' nhsn-link__ds-subnav-tab--current' : ''}`}
                aria-current={current ? 'page' : undefined}
                onClick={() => onTab?.(tab.id)}>
                {(tab.id === 'dashboard' || tab.dashboard) && <LuHouse size={16} aria-hidden="true" focusable="false" />}
                {tab.n !== undefined && <span className="nhsn-link__ds-subnav-num">{tab.n}</span>}
                {saving && (
                  <>
                    <LuLoaderCircle size={14} className="nhsn-link__ds-spin" aria-hidden="true" focusable="false" />
                    <span className="nhsn-link__visually-hidden">{savingLabel}</span>
                  </>
                )}
                <span className="nhsn-link__ds-subnav-text">{tab.label}</span>
              </button>
            );
          })}
        </div>
        {subtasks.length > 0 && (
          <div className="nhsn-link__ds-subnav-subtasks">
            {subtasks.map((subtask, index) => {
              const current = subtask.id === activeSubtask;
              return (
                <Fragment key={subtask.id}>
                  {index > 0 && <span className="nhsn-link__ds-subnav-divider" aria-hidden="true" />}
                  <button
                    type="button"
                    className={`nhsn-link__ds-subnav-subtask${current ? ' nhsn-link__ds-subnav-subtask--current' : ''}${subtask.na ? ' nhsn-link__ds-subnav-subtask--na' : ''}`}
                    aria-current={current ? 'page' : undefined}
                    aria-disabled={subtask.na || undefined}
                    onClick={() => onSubtask?.(subtask.id)}>
                    {subtask.label}
                    {subtask.saving && (
                      <>
                        <LuLoaderCircle size={12} className="nhsn-link__ds-spin" aria-hidden="true" focusable="false" />
                        <span className="nhsn-link__visually-hidden">{savingLabel}</span>
                      </>
                    )}
                  </button>
                </Fragment>
              );
            })}
          </div>
        )}
      </div>
      <div className="nhsn-link__ds-subnav-meta">
        <span>
          <b>{facilityLabel}</b>{' '}
          <button type="button" className="nhsn-link__ds-subnav-value" onClick={() => onEditFacility?.()}>
            {facilityName} <LuPencil size={12} aria-hidden="true" focusable="false" />
          </button>
        </span>
        <span className="nhsn-link__ds-subnav-ehr">
          <b>{ehrLabel}</b>{' '}
          <button
            type="button"
            className="nhsn-link__ds-subnav-value"
            aria-label={changeEhrLabel}
            onClick={() => onEditEhr?.()}>
            {ehr} <LuPencil size={12} aria-hidden="true" focusable="false" />
          </button>
        </span>
      </div>
    </nav>
  );
}
