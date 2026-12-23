import type {ReactNode} from 'react';
import './AppHeader.css';
import {Icon} from './Icon';
import {APP_HEADER_ICON_SIZE, ARIA_HAS_POPUP, ICON_NAME, PAGE_HEADER_ICON_SIZE} from '../shared/appConstants';

export interface AppHeaderControl {
  label: string;
  onClick: () => void;
}

export interface AppHeaderLink {
  className: string;
  children: ReactNode;
}

export interface AppHeaderBack {
  navLabel: string;
  label: string;
  renderLink: (link: AppHeaderLink) => ReactNode;
}

export interface AppHeaderProps {
  back?: AppHeaderBack;
  facilityName: string;
  ehr?: {
    label: string;
    value: string;
    change: AppHeaderControl & {ariaLabel: string};
  };
  savedLabel?: string;
  actions?: ReactNode;
}

export function AppHeader({back, facilityName, ehr, savedLabel, actions}: AppHeaderProps) {
  const facility = (
    <span className={back ? 'nhsn-link__ds-app-header-facility' : 'nhsn-link__ds-app-header-facility nhsn-link__ds-app-header-facility--lead'}>
      <Icon name={ICON_NAME.BUILDING} size={APP_HEADER_ICON_SIZE} />
      <b>{facilityName}</b>
    </span>
  );

  return (
    <div className="nhsn-link__ds-app-header">
      {back ? (
        <nav className="nhsn-link__ds-app-header-where" aria-label={back.navLabel}>
          {back.renderLink({
            className: 'nhsn-link__ds-app-header-back',
            children: (
              <>
                <Icon name={ICON_NAME.ARROW_LEFT} size={APP_HEADER_ICON_SIZE} />
                {back.label}
              </>
            )
          })}
        </nav>
      ) : (
        <div className="nhsn-link__ds-app-header-where">{facility}</div>
      )}
      <div className="nhsn-link__ds-app-header-context">
        {back && facility}
        {ehr && (
          <span>
            {ehr.label} <b>{ehr.value}</b>
            <button
              type="button"
              className="nhsn-link__ds-app-header-change"
              aria-label={ehr.change.ariaLabel}
              aria-haspopup={ARIA_HAS_POPUP.DIALOG}
              onClick={ehr.change.onClick}>
              {ehr.change.label}
            </button>
          </span>
        )}
        {savedLabel && (
          <span>
            <Icon name={ICON_NAME.CHECK} size={PAGE_HEADER_ICON_SIZE} />
            {savedLabel}
          </span>
        )}
        {actions && <span className="nhsn-link__ds-app-header-actions">{actions}</span>}
      </div>
    </div>
  );
}
