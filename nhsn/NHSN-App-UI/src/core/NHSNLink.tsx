import React, {useEffect, useMemo} from 'react';
// Global styles (tokens, shared components) first, so screen stylesheets imported below win at equal specificity.
import './nhsn-tokens.css';
import './NHSNLink.css';
import {useQuery} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from './api/ApiClientContext';
import type {UserInfoResponse} from './api/contracts';
import {ConfigurationScreen} from './ConfigurationScreen';
import {NHSNLoadingIndicator} from './fields';
import {Home} from './Home';
import {FacilityInfoScreen} from './onboarding/steps/facility-info/FacilityInfoScreen';
import {setAppLocale} from './localization/i18n';
import {WelcomeStep} from './onboarding/steps/welcome/WelcomeStep';
import {ROUTE_ID, ROUTING_MODE, SESSION_BLOCK, type RoutingMode} from './routing/constants';
import {sessionGuard} from './routing/guards';
import {createHistory} from './routing/hostBridge';
import {RouteLink} from './routing/Link';
import {normalizeBaseUrl} from './routing/paths';
import {getRoute, type RouteTarget} from './routing/routes';
import {RouterProvider, useRouter, type RouteChange, type RouterHandle} from './routing/RouterProvider';
import {QUERY_KEYS} from './shared/appConstants';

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
      <RouterProvider
        key={`${routing}:${normalizedBaseUrl}`}
        baseUrl={normalizedBaseUrl}
        history={history}
        user={userInfo.data}
        onRouteChange={onRouteChange}
        onDirtyChange={onDirtyChange}
        handleRef={handleRef}>
        <RouteOutlet user={userInfo.data} />
      </RouterProvider>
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

/** Onboarding routes linked from the placeholder dashboard; the router's guards redirect any that are locked. */
const DASHBOARD_LINKS: readonly RouteTarget[] = [
  {id: ROUTE_ID.FACILITY},
  {id: ROUTE_ID.SERVER},
  {id: ROUTE_ID.HSLOC},
  {id: ROUTE_ID.ENCOUNTER}
];

function RouteOutlet({user}: {user: UserInfoResponse}) {
  const {route} = useRouter();

  switch (route.id) {
    case ROUTE_ID.WELCOME:
      return <WelcomeStep />;
    case ROUTE_ID.HOME:
      return <Home userInfo={user} />;
    case ROUTE_ID.CONFIGURATION:
      return <ConfigurationScreen />;
    case ROUTE_ID.DASHBOARD:
      return <Placeholder route={route} links={DASHBOARD_LINKS} />;
    case ROUTE_ID.FACILITY:
      return <FacilityInfoScreen user={user} />;
    default:
      return <Placeholder route={route} links={[{id: ROUTE_ID.DASHBOARD}]} />;
  }
}

function Placeholder({route, links}: {route: RouteTarget; links: readonly RouteTarget[]}) {
  const {t} = useTranslation(['onboarding', 'common']);
  const titleKey = getRoute(route.id).titleKey;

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
