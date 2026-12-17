export interface HistoryAdapter {
  pathname: () => string;
  push: (path: string) => void;
  replace: (path: string) => void;
  /** Back/Forward. Fires for the host's own navigation too, so the router must check ownership. */
  listen: (onPop: (pathname: string) => void) => () => void;
}

export function createPathHistory(): HistoryAdapter {
  return {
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
