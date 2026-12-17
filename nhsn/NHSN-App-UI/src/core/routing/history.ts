export interface HistoryAdapter {
  pathname: () => string;
  push: (path: string) => void;
  replace: (path: string) => void;
  /** Back/Forward. Fires for the host's own navigation too, so the router must check ownership. */
  listen: (onPop: (pathname: string) => void) => () => void;
  /** The `href` a link to `path` carries, so opening it in a new tab lands on the same route. */
  href: (path: string) => string;
}

const asIs = (path: string) => path;

export function createPathHistory(): HistoryAdapter {
  return {
    href: asIs,
    pathname: () => window.location.pathname,
    push: path => window.history.pushState(window.history.state, '', path),
    replace: path => window.history.replaceState(window.history.state, '', path),
    listen: onPop => {
      const handler = () => onPop(window.location.pathname);
      window.addEventListener('popstate', handler);
      return () => window.removeEventListener('popstate', handler);
    }
  };
}

const HASH_PREFIX = '#';
const ROUTE_FRAGMENT_PREFIX = '/';

/** The route in the fragment, or undefined when the fragment is the host's own anchor (`#main`). */
function routeFragment(): string | undefined {
  const fragment = window.location.hash.slice(HASH_PREFIX.length);
  if (!fragment) {
    return ROUTE_FRAGMENT_PREFIX;
  }
  return fragment.startsWith(ROUTE_FRAGMENT_PREFIX) ? fragment : undefined;
}

function hashUrl(path: string): string {
  return `${window.location.pathname}${window.location.search}${HASH_PREFIX}${path}`;
}

/**
 * The route lives after `#`; the host's pathname and query stay exactly as it served them. The
 * embed's default: the NHSN App serves the page under a per-module prefix (`/ps1500/…`) that it
 * resolves its own relative links against and sends to its server on reload, and the fragment
 * reaches neither.
 */
export function createHashHistory(): HistoryAdapter {
  return {
    // Fragment-only, so the browser keeps the host's pathname and query when it resolves the link.
    href: path => `${HASH_PREFIX}${path}`,
    pathname: () => routeFragment() ?? ROUTE_FRAGMENT_PREFIX,
    push: path => window.history.pushState(window.history.state, '', hashUrl(path)),
    replace: path => window.history.replaceState(window.history.state, '', hashUrl(path)),
    listen: onPop => {
      const handler = () => {
        const route = routeFragment();
        // A host anchor is not a route: leave the screen where it is.
        if (route !== undefined) {
          onPop(route);
        }
      };
      window.addEventListener('popstate', handler);
      return () => window.removeEventListener('popstate', handler);
    }
  };
}

export interface MemoryHistory extends HistoryAdapter {
  /** Moves through the entries like Back (-1) and Forward (1), notifying listeners. */
  go: (delta: number) => void;
  entries: () => readonly string[];
}

export function createMemoryHistory(initialPath: string): MemoryHistory {
  const stack = [initialPath];
  let index = 0;
  const listeners = new Set<(pathname: string) => void>();

  return {
    href: asIs,
    pathname: () => stack[index],
    push: path => {
      stack.splice(index + 1, stack.length, path);
      index = stack.length - 1;
    },
    replace: path => {
      stack[index] = path;
    },
    listen: onPop => {
      listeners.add(onPop);
      return () => listeners.delete(onPop);
    },
    go: delta => {
      const next = Math.min(Math.max(index + delta, 0), stack.length - 1);
      if (next !== index) {
        index = next;
        listeners.forEach(listener => listener(stack[index]));
      }
    },
    entries: () => [...stack]
  };
}
