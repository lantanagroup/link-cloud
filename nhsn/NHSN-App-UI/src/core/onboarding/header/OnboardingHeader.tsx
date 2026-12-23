import {useState} from 'react';
import {useTranslation} from 'react-i18next';
import type {UserInfoResponse} from '../../api/contracts';
import {AppHeader, ButtonContent, buttonClassName} from '../../fields';
import {HelpButton} from '../../help';
import {ROUTE_ID, ROUTE_KIND} from '../../routing/constants';
import {RouteLink} from '../../routing/Link';
import {getRoute} from '../../routing/routes';
import {useRouter} from '../../routing/RouterProvider';
import {ICON_NAME, NEW_BUTTON_SIZE, NEW_BUTTON_VARIANT} from '../../shared/appConstants';
import {useSaveStatus} from '../SaveStatusContext';
import {SAVED_TIME_FORMAT} from './constants';
import {EhrDialog} from './EhrDialog';
import './OnboardingHeader.css';

export interface OnboardingHeaderProps {
  user: UserInfoResponse;
}

export function OnboardingHeader({user}: OnboardingHeaderProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {route} = useRouter();
  const {savedAt} = useSaveStatus();
  const [ehrOpen, setEhrOpen] = useState(false);

  const onTask = getRoute(route.id).kind === ROUTE_KIND.TASK;
  const facilityName = user.facilityName ?? user.facilityId ?? '';
  const ehr = user.vendor;

  return (
    <>
      <AppHeader
        back={
          onTask
            ? {
                navLabel: t('appHeader.where'),
                label: t('appHeader.back'),
                renderLink: ({className, children}) => (
                  <RouteLink to={{id: ROUTE_ID.DASHBOARD}} className={className}>
                    {children}
                  </RouteLink>
                )
              }
            : undefined
        }
        facilityName={facilityName}
        ehr={
          ehr && {
            label: t('appHeader.ehr'),
            value: ehr,
            change: {label: t('appHeader.change'), ariaLabel: t('appHeader.changeEhr', {ehr}), onClick: () => setEhrOpen(true)}
          }
        }
        savedLabel={savedAt ? t('appHeader.saved', {time: savedAt, formatParams: {time: SAVED_TIME_FORMAT}}) : undefined}
        actions={
          <>
            {ehr && (
              <RouteLink
                to={{id: ROUTE_ID.SUMMARY}}
                className={buttonClassName(NEW_BUTTON_VARIANT.TERTIARY, NEW_BUTTON_SIZE.SM)}
                ariaLabel={t('appHeader.summaryLabel')}>
                <ButtonContent label={t('appHeader.summary')} iconLeft={ICON_NAME.LIST} iconRight={null} />
              </RouteLink>
            )}
            <HelpButton />
          </>
        }
      />
      {ehrOpen && ehr && <EhrDialog current={ehr} onClose={() => setEhrOpen(false)} />}
    </>
  );
}
