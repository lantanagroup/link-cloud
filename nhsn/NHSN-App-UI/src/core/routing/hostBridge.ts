import {HOST_EVENT, NAVIGATION_OUTCOME, ROUTE_ID, ROUTING_MODE, type NavigationOutcome, type RoutingMode} from './constants';
import {createMemoryHistory, createPathHistory, type HistoryAdapter} from './history';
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

/** Anything other than `memory` is the default, path routing. */
export function routingMode(attribute: string | null): RoutingMode {
  return attribute === ROUTING_MODE.MEMORY ? ROUTING_MODE.MEMORY : ROUTING_MODE.PATH;
}

/** Memory mode starts at the component's root and never reads or writes the window URL. */
export function createHistory(mode: RoutingMode, baseUrl: string): HistoryAdapter {
  return mode === ROUTING_MODE.MEMORY ? createMemoryHistory(build({id: ROUTE_ID.ROOT}, baseUrl)) : createPathHistory();
}
