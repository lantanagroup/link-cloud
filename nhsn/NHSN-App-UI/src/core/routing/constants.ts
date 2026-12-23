export const ROUTE_ID = {
  ROOT: 'root',
  WELCOME: 'welcome',
  DASHBOARD: 'dashboard',
  STAGE: 'stage',
  FACILITY: 'facility',
  SERVER: 'server',
  HSLOC: 'hsloc',
  ENCOUNTER: 'encounter',
  SUMMARY: 'summary',
  HOME: 'home',
  CONFIGURATION: 'configuration'
} as const;
export type RouteId = (typeof ROUTE_ID)[keyof typeof ROUTE_ID];

export const ROUTE_PATH = {
  ROOT: '/',
  WELCOME: '/welcome',
  DASHBOARD: '/onboarding',
  STAGE: '/onboarding/stage/:n',
  FACILITY: '/onboarding/facility',
  SERVER: '/onboarding/server',
  HSLOC: '/onboarding/hsloc',
  ENCOUNTER: '/onboarding/encounter',
  SUMMARY: '/onboarding/summary',
  HOME: '/home',
  CONFIGURATION: '/configuration'
} as const;

export const ROUTE_PARAM = {
  STAGE: 'n'
} as const;

export const ROUTE_KIND = {
  REDIRECT: 'redirect',
  PAGE: 'page',
  TASK: 'task'
} as const;
export type RouteKind = (typeof ROUTE_KIND)[keyof typeof ROUTE_KIND];

export const ROUTE_AREA = {
  ONBOARDING: 'onboarding',
  APP: 'app'
} as const;
export type RouteArea = (typeof ROUTE_AREA)[keyof typeof ROUTE_AREA];

export const NAVIGATION_SOURCE = {
  INITIAL: 'initial',
  USER: 'user',
  POP: 'pop',
  HOST: 'host'
} as const;
export type NavigationSource = (typeof NAVIGATION_SOURCE)[keyof typeof NAVIGATION_SOURCE];

export const NAVIGATION_OUTCOME = {
  COMMITTED: 'committed',
  BLOCKED: 'blocked',
  IGNORED: 'ignored'
} as const;
export type NavigationOutcome = (typeof NAVIGATION_OUTCOME)[keyof typeof NAVIGATION_OUTCOME];

export const HISTORY_ACTION = {
  PUSH: 'push',
  REPLACE: 'replace',
  NONE: 'none'
} as const;
export type HistoryAction = (typeof HISTORY_ACTION)[keyof typeof HISTORY_ACTION];

export const ROUTING_MODE = {
  PATH: 'path',
  HASH: 'hash',
  MEMORY: 'memory'
} as const;
export type RoutingMode = (typeof ROUTING_MODE)[keyof typeof ROUTING_MODE];

export const SESSION_BLOCK = {
  LOADING: 'loading',
  ERROR: 'error',
  NO_USER: 'noUser',
  MISSING_ROLE: 'missingRole',
  MISSING_FACILITY: 'missingFacility'
} as const;
export type SessionBlock = (typeof SESSION_BLOCK)[keyof typeof SESSION_BLOCK];

export const GUARD_DECISION = {
  ALLOW: 'allow',
  REDIRECT: 'redirect'
} as const;

export const MAX_REDIRECT_HOPS = 5;
export const REDIRECT_LOOP_MESSAGE = 'Route redirects did not settle; check the route table for a loop.';

export const HOST_EVENT = {
  ROUTE_CHANGE: 'nhsn-link:route-change',
  DIRTY_CHANGE: 'nhsn-link:dirty-change',
  ONBOARDING_COMPLETE: 'nhsn-link:onboarding-complete'
} as const;

export const HOST_ATTRIBUTE = {
  BASE_URL: 'baseurl',
  API_BASE_URL: 'apibaseurl',
  LOCALE: 'locale',
  ROUTING: 'routing'
} as const;
/** The embed's base in path and memory routing; hash routing needs none (ROOT_BASE_URL), as nothing else lives in the fragment. */
export const DEFAULT_EMBED_BASE_URL = '/nhsnlink';
export const DEFAULT_API_BASE_URL = '/api';
export const ROOT_BASE_URL = '/';
