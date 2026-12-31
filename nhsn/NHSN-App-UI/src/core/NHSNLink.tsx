import React, {useEffect, useMemo} from 'react';
// Global styles (tokens, shared components) first, so screen stylesheets imported below win at equal specificity.
import {NotificationProvider} from './notifications/NotificationProvider';
import './nhsn-tokens.css';
import './NHSNLink.css';
import {useQuery} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from './api/ApiClientContext';
import type {UserInfoResponse} from './api/contracts';
import {NHSNLoadingIndicator} from './fields';
import {HelpProvider, useHelp} from './help';
import {FacilityInfoScreen} from './onboarding/steps/facility-info/FacilityInfoScreen';
import {setAppLocale} from './localization/i18n';
import {SaveStatusProvider} from './onboarding/SaveStatusContext';
import {TaskLayout} from './onboarding/taskLayout/TaskLayout';
import {DashboardStep} from './onboarding/steps/dashboard/DashboardStep';
import {HslocStep} from './onboarding/steps/hsloc/HslocStep';
import {EncounterStep} from './onboarding/steps/encounter/EncounterStep';
import {PoiStep} from './onboarding/steps/poi/PoiStep';
import {POI_TASK} from './onboarding/steps/poi/constants';
import {ServerStep} from './onboarding/steps/server/ServerStep';
import {SummaryStep} from './onboarding/steps/summary/SummaryStep';
import {WelcomeStep} from './onboarding/steps/welcome/WelcomeStep';
import {TaskFooterProvider} from './onboarding/TaskFooterHost';
import {TaskPage} from './onboarding/tasks/TaskPage';
import {ROUTE_ID, ROUTE_KIND, ROUTING_MODE, SESSION_BLOCK, type RoutingMode} from './routing/constants';
import {sessionGuard} from './routing/guards';
import {createHistory} from './routing/hostBridge';
import {RouteLink} from './routing/Link';
import {normalizeBaseUrl} from './routing/paths';
import {getRoute, type RouteTarget} from './routing/routes';
import {RouterProvider, useRouter, type RouteChange, type RouterHandle} from './routing/RouterProvider';
import {ENCOUNTER_TASK, HSLOC_TASK, QUERY_KEYS, SERVER_TASK} from './shared/appConstants';

export interface NHSNLinkProps {
  baseUrl?: string;
  locale?: string;
  /** 'path' (default) reads and writes the window URL below baseUrl; 'hash' only the fragment (the embed's default); 'memory' leaves it alone. */
  routing?: RoutingMode;
  onRouteChange?: (change: RouteChange) => void;
  onDirtyChange?: (dirty: boolean) => void;
  handleRef?: React.Ref<RouterHandle>;
}

/**
 * The component both builds render.
 *
 * Takes no API client and no user: the client is injected at each entry
 * point's composition root, and the user context is server-observed. There is
 * deliberately no prop by which a caller can assert a facility or a role.
 *
 * Minimal shell over the new routing foundation: onboarding routes render a
 * placeholder until their screens are added.
 */
export function NHSNLink({
  baseUrl = '/',
  locale,
  routing = ROUTING_MODE.PATH,
  onRouteChange,
  onDirtyChange,
  handleRef
}: NHSNLinkProps) {
  const api = useApiClient();
  const userInfo = useQuery({
    queryKey: [QUERY_KEYS.USER_INFO],
    queryFn: () => api.getUserInfo(),
    staleTime: Infinity
  });

  useEffect(() => {
    void setAppLocale(locale);
  }, [locale]);

  const normalizedBaseUrl = useMemo(() => normalizeBaseUrl(baseUrl), [baseUrl]);
  const history = useMemo(() => createHistory(routing, normalizedBaseUrl), [routing, normalizedBaseUrl]);

  const block = sessionGuard({loading: userInfo.isPending, error: userInfo.isError, user: userInfo.data});
  if (block || !userInfo.data) {
    return (
      <div className="nhsn-link">
        <SessionBlocked block={block ?? SESSION_BLOCK.NO_USER} />
      </div>
    );
  }

  return (
    <div className="nhsn-link">
      <NotificationProvider>
        <RouterProvider
          key={`${routing}:${normalizedBaseUrl}`}
          baseUrl={normalizedBaseUrl}
          history={history}
          user={userInfo.data}
          onRouteChange={onRouteChange}
          onDirtyChange={onDirtyChange}
          handleRef={handleRef}>
          <SaveStatusProvider>
            <HelpProvider>
              <TaskFooterProvider>
                <div className="nhsn-link__shell">
                  <div className="nhsn-link__shell-body">
                    <RouteOutlet user={userInfo.data} />
                  </div>
                </div>
              </TaskFooterProvider>
            </HelpProvider>
          </SaveStatusProvider>
        </RouterProvider>
      </NotificationProvider>
    </div>
  );
}

function SessionBlocked({block}: {block: string}) {
  const {t} = useTranslation('common');
  switch (block) {
    case SESSION_BLOCK.LOADING:
      return <NHSNLoadingIndicator />;
    case SESSION_BLOCK.ERROR:
      return <div className="nhsn-link__state">{t('state.loadUserContextError')}</div>;
    case SESSION_BLOCK.MISSING_ROLE:
      return (
        <div className="nhsn-link__panel">
          <h2>{t('auth.missingAccessTitle')}</h2>
          <p>{t('auth.missingAccessDescription')}</p>
        </div>
      );
    case SESSION_BLOCK.MISSING_FACILITY:
      return (
        <div className="nhsn-link__panel">
          <h2>{t('auth.missingFacilityTitle')}</h2>
          <p>{t('auth.missingFacilityDescription')}</p>
        </div>
      );
    default:
      return <div className="nhsn-link__state">{t('state.noUserContext')}</div>;
  }
}

function RouteOutlet({user}: {user: UserInfoResponse}) {
  const {t} = useTranslation('onboarding');
  const {route, navigating} = useRouter();
  const screen = <RouteScreen user={user} />;

  return (
    <>
      {getRoute(route.id).kind === ROUTE_KIND.TASK ? <TaskLayout user={user}>{screen}</TaskLayout> : screen}
      {navigating && (
        <div className="nhsn-link__route-saving" aria-hidden="true">
          <NHSNLoadingIndicator />
        </div>
      )}
      <p className="nhsn-link__visually-hidden" role="status">
        {navigating ? t('appHeader.routeSaving') : ''}
      </p>
    </>
  );
}

function RouteScreen({user}: {user: UserInfoResponse}) {
  const {route} = useRouter();
  const help = useHelp();

  switch (route.id) {
    case ROUTE_ID.WELCOME:
      return <WelcomeStep />;
    case ROUTE_ID.SERVER:
      return (
        <TaskPage task={SERVER_TASK}>
          {({task, onSaved, reload}) => (
            <ServerStep facilityId={user.facilityId ?? ''} task={task} onSaved={onSaved} onReload={() => void reload()} onMoreInHelp={() => help.open()} />
          )}
        </TaskPage>
      );
    case ROUTE_ID.HSLOC:
      return (
        <TaskPage task={HSLOC_TASK}>
          {({task, onSaved, reload}) => (
            <HslocStep facilityId={user.facilityId ?? ''} task={task} onSaved={onSaved} onReload={() => void reload()} onMoreInHelp={() => help.open()} />
          )}
        </TaskPage>
      );
    case ROUTE_ID.ENCOUNTER:
      return (
        <TaskPage task={ENCOUNTER_TASK}>
          {({task, onSaved, reload}) => (
            <EncounterStep facilityId={user.facilityId ?? ''} task={task} onSaved={onSaved} onReload={() => void reload()} onMoreInHelp={() => help.open()} />
          )}
        </TaskPage>
      );
    case ROUTE_ID.POI:
      return (
        <TaskPage task={POI_TASK}>
          {({task, onSaved, reload}) => (
            <PoiStep
              facilityId={user.facilityId ?? ''}
              vendor={user.vendor}
              task={task}
              onSaved={onSaved}
              onReload={() => void reload()}
              onMoreInHelp={() => help.open()}
            />
          )}
        </TaskPage>
      );
    case ROUTE_ID.DASHBOARD:
      return <DashboardStep user={user} />;
    case ROUTE_ID.FACILITY:
      return <FacilityInfoScreen user={user} />;
    case ROUTE_ID.SUMMARY:
      return <SummaryStep user={user} />;
    default:
      return <Placeholder route={route} links={[{id: ROUTE_ID.DASHBOARD}]} />;
  }
}

function Placeholder({route, links}: {route: RouteTarget; links: readonly RouteTarget[]}) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {titleKey} = getRoute(route.id);

  return (
    <div className="nhsn-link__panel">
      {titleKey && <h2>{t(titleKey)}</h2>}
      <p>{t('onboarding:messages.stepNotImplemented')}</p>
      <ul>
        {links.map(link => {
          const linkTitle = getRoute(link.id).titleKey;
          return (
            <li key={link.id}>
              <RouteLink to={link}>{linkTitle ? t(linkTitle) : link.id}</RouteLink>
            </li>
          );
        })}
      </ul>
    </div>
  );
}
