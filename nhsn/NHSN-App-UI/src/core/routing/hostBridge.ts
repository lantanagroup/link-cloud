import {
  DEFAULT_EMBED_BASE_URL,
  HOST_EVENT,
  NAVIGATION_OUTCOME,
  ROOT_BASE_URL,
  ROUTE_ID,
  ROUTING_MODE,
  type NavigationOutcome,
  type RoutingMode
} from './constants';
import {createHashHistory, createMemoryHistory, createPathHistory, type HistoryAdapter} from './history';
import {build} from './paths';
import type {RouteChange, RouterHandle} from './RouterProvider';

export interface HostBridge {
  handle: {current: RouterHandle | null};
  onRouteChange: (change: RouteChange) => void;
  onDirtyChange: (dirty: boolean) => void;
  onOnboardingComplete: () => void;
  /** Navigates to a path under baseurl; a path outside it is ignored. */
  navigate: (path: string) => Promise<NavigationOutcome>;
  /** Saves the open task and resolves false if the user must stay. True when nothing is open. */
  canLeave: () => Promise<boolean>;
}

export function createHostBridge(element: HTMLElement): HostBridge {
  const emit = (type: string, detail?: unknown) =>
    element.dispatchEvent(new CustomEvent(type, {detail, bubbles: true, composed: true}));
  const handle: HostBridge['handle'] = {current: null};

  return {
    handle,
    onRouteChange: change => emit(HOST_EVENT.ROUTE_CHANGE, change),
    onDirtyChange: dirty => emit(HOST_EVENT.DIRTY_CHANGE, {dirty}),
    onOnboardingComplete: () => emit(HOST_EVENT.ONBOARDING_COMPLETE),
    navigate: path => handle.current?.navigate(path) ?? Promise.resolve(NAVIGATION_OUTCOME.IGNORED),
    canLeave: () => handle.current?.canLeave() ?? Promise.resolve(true)
  };
}

/** The embed's `routing` attribute. `path` and `memory` only when asked for; anything else is hash (see createHashHistory). */
export function routingMode(attribute: string | null): RoutingMode {
  if (attribute === ROUTING_MODE.PATH || attribute === ROUTING_MODE.MEMORY) {
    return attribute;
  }
  return ROUTING_MODE.HASH;
}

/** The embed's base when the host sets no `baseurl`. */
export function defaultEmbedBaseUrl(mode: RoutingMode): string {
  return mode === ROUTING_MODE.HASH ? ROOT_BASE_URL : DEFAULT_EMBED_BASE_URL;
}

/** Memory mode starts at the component's root and never reads or writes the window URL. */
export function createHistory(mode: RoutingMode, baseUrl: string): HistoryAdapter {
  switch (mode) {
    case ROUTING_MODE.MEMORY:
      return createMemoryHistory(build({id: ROUTE_ID.ROOT}, baseUrl));
    case ROUTING_MODE.HASH:
      return createHashHistory();
    default:
      return createPathHistory();
  }
}
