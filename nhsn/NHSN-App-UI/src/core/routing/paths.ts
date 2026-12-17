import {ROOT_BASE_URL, ROUTE_ID} from './constants';
import {ROUTES, type RouteDef, type RouteTarget} from './routes';

const SEPARATOR = '/';
const PARAM_PREFIX = ':';

/**
 * The host owns the URL. We read and write only below `baseurl`, so every path goes through these
 * two functions and nothing else in the component parses `location`.
 */
export function normalizeBaseUrl(baseUrl: string | undefined): string {
  if (!baseUrl || baseUrl === ROOT_BASE_URL) {
    return ROOT_BASE_URL;
  }
  const trimmed = baseUrl.endsWith(SEPARATOR) ? baseUrl.slice(0, -1) : baseUrl;
  return trimmed.startsWith(SEPARATOR) ? trimmed : `${SEPARATOR}${trimmed}`;
}

/** The part of `pathname` below `baseUrl`, or undefined when the path is the host's (G0). */
export function ownPath(pathname: string, baseUrl: string): string | undefined {
  const base = normalizeBaseUrl(baseUrl);
  if (base === ROOT_BASE_URL) {
    return pathname || SEPARATOR;
  }
  if (pathname === base) {
    return SEPARATOR;
  }
  return pathname.startsWith(`${base}${SEPARATOR}`) ? pathname.slice(base.length) : undefined;
}

function segments(path: string): string[] {
  return path.split(SEPARATOR).filter(Boolean);
}

function match(route: RouteDef, parts: string[]): RouteTarget | undefined {
  const pattern = segments(route.path);
  if (pattern.length !== parts.length) {
    return undefined;
  }
  const params: Record<string, string> = {};
  for (let index = 0; index < pattern.length; index += 1) {
    const expected = pattern[index];
    if (expected.startsWith(PARAM_PREFIX)) {
      const value = decode(parts[index]);
      if (value === undefined) {
        return undefined;
      }
      params[expected.slice(PARAM_PREFIX.length)] = value;
    } else if (expected !== parts[index]) {
      return undefined;
    }
  }
  return Object.keys(params).length > 0 ? {id: route.id, params} : {id: route.id};
}

function decode(value: string): string | undefined {
  try {
    return decodeURIComponent(value);
  } catch {
    return undefined;
  }
}

/**
 * The route a path names. Undefined both for a host path (outside `baseUrl`) and for a path under it
 * that no route matches; `ownPath` tells the two apart.
 */
export function parse(pathname: string, baseUrl: string, routes: readonly RouteDef[] = ROUTES): RouteTarget | undefined {
  const rest = ownPath(pathname, baseUrl);
  if (rest === undefined) {
    return undefined;
  }
  const parts = segments(rest);
  for (const route of routes) {
    const target = match(route, parts);
    if (target) {
      return target;
    }
  }
  return undefined;
}

export function build(target: RouteTarget, baseUrl: string, routes: readonly RouteDef[] = ROUTES): string {
  const route = routes.find(candidate => candidate.id === target.id) ?? routes.find(candidate => candidate.id === ROUTE_ID.ROOT);
  const parts = segments(route?.path ?? SEPARATOR).map(part =>
    part.startsWith(PARAM_PREFIX) ? encodeURIComponent(target.params?.[part.slice(PARAM_PREFIX.length)] ?? '') : part
  );
  const base = normalizeBaseUrl(baseUrl);
  const prefix = base === ROOT_BASE_URL ? '' : base;
  const path = parts.length > 0 ? `${prefix}${SEPARATOR}${parts.join(SEPARATOR)}` : prefix;
  return path || SEPARATOR;
}
