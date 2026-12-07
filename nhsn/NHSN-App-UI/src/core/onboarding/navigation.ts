import type {StepTarget} from './types';
import {isStepId} from './types';

/**
 * URL mirroring for the step machine.
 *
 * There is no router. React Router assumes it owns the window URL; embedded,
 * the NHSN App owns it, may rewrite it at the gateway, and may run its own
 * router. We write our step to the URL so back/forward and reload hold the
 * user's place, and we read it back only through resolveStep().
 *
 * Where in the URL we write depends on the routing mode:
 *
 * - 'path' — the route is the pathname (`/onboarding/fhir`). The standalone
 *   app, which owns its page.
 * - 'hash' — the route is the fragment (`…/showX.action#/onboarding/fhir`)
 *   and the pathname is left exactly as the host served it. The embed: the
 *   NHSN App's page sits under a per-module prefix we cannot know
 *   (`/ps1500/…`, and others), its navigation uses relative links that
 *   resolve against the pathname's directory, and a reload sends the
 *   pathname to its server. Changing the pathname broke all three; the
 *   fragment never leaves the browser and resolves no links.
 */

export type RoutingMode = 'path' | 'hash';

export function isRoutingMode(value: string | null | undefined): value is RoutingMode {
  return value === 'path' || value === 'hash';
}

/**
 * The route the URL currently carries, in the mode's terms.
 *
 * Returns undefined in hash mode when the fragment is not a route of ours —
 * an in-page anchor the host uses (`#main`) must not read as "home".
 */
export function readRoutePath(mode: RoutingMode): string | undefined {
  if (mode === 'path') {
    return window.location.pathname;
  }
  const fragment = window.location.hash.replace(/^#/, '');
  if (!fragment) {
    return '/';
  }
  return fragment.startsWith('/') ? fragment : undefined;
}

/**
 * Pushes a history entry for `routePath` unless the URL already carries it.
 *
 * Hash mode keeps the host's pathname and query string untouched: the query
 * may be the host's own state, and dropping it would change what a reload
 * asks its server for.
 */
export function writeRoutePath(routePath: string, mode: RoutingMode, state: unknown = {}): void {
  if (readRoutePath(mode) === routePath) {
    return;
  }
  const url =
    mode === 'hash'
      ? `${window.location.pathname}${window.location.search}#${routePath}`
      : routePath;
  window.history.pushState(state, '', url);
}

export function normalizeBaseUrl(baseUrl: string): string {
  if (!baseUrl || baseUrl === '/') {
    return '/';
  }
  const trimmed = baseUrl.endsWith('/') ? baseUrl.slice(0, -1) : baseUrl;
  return trimmed.startsWith('/') ? trimmed : `/${trimmed}`;
}

export function buildStepPath(target: StepTarget, baseUrl: string): string {
  const base = normalizeBaseUrl(baseUrl);
  const prefix = base === '/' ? '' : base;
  const segments = [prefix, 'onboarding', target.stepId];

  if (target.view) {
    segments.push(target.view.view);
    const id = target.view.params?.id;
    if (id) {
      segments.push(encodeURIComponent(id));
    }
  }

  return segments.join('/') || '/';
}

/**
 * Returns undefined when the path is not ours.
 *
 * Embedded, popstate also fires for the host's own navigation, so an
 * unparseable path must leave the wizard where it is rather than moving it.
 */
export function parseStepPath(pathname: string | undefined, baseUrl: string): StepTarget | undefined {
  if (pathname === undefined) {
    return undefined;
  }
  const base = normalizeBaseUrl(baseUrl);
  let rest = pathname;

  if (base !== '/') {
    if (!pathname.startsWith(base)) {
      return undefined;
    }
    rest = pathname.slice(base.length);
  }

  const parts = rest.split('/').filter(Boolean);
  if (parts[0] !== 'onboarding') {
    return undefined;
  }

  const stepId = parts[1];
  if (!stepId || !isStepId(stepId)) {
    return undefined;
  }

  const view = parts[2];
  if (!view) {
    return {stepId};
  }

  const id = parts[3] ? decodeURIComponent(parts[3]) : undefined;
  return {
    stepId,
    view: {stepId, view, params: id ? {id} : undefined}
  };
}

export function sameTarget(a: StepTarget | undefined, b: StepTarget | undefined): boolean {
  if (!a || !b) {
    return a === b;
  }
  return (
    a.stepId === b.stepId &&
    a.view?.view === b.view?.view &&
    a.view?.params?.id === b.view?.params?.id
  );
}
