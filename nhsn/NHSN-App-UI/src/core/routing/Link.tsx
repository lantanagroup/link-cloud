import type {MouseEvent, ReactNode} from 'react';
import {useRouter} from './RouterProvider';
import {sameTarget, type RouteTarget} from './routes';

const PRIMARY_BUTTON = 0;

export interface RouteLinkProps {
  to: RouteTarget;
  className?: string;
  activeClassName?: string;
  ariaLabel?: string;
  children: ReactNode;
}

/** Only a plain left click is ours; modified clicks open a new tab or window the browser's way. */
function isPlainClick(event: MouseEvent<HTMLAnchorElement>): boolean {
  return (
    event.button === PRIMARY_BUTTON &&
    !event.defaultPrevented &&
    !event.metaKey &&
    !event.ctrlKey &&
    !event.shiftKey &&
    !event.altKey
  );
}

/**
 * A real `<a href>` to a route, so it can be opened in a new tab, copied and read as a link. A plain
 * click goes through `navigate()` and its guards instead of reloading the page.
 */
export function RouteLink({to, className, activeClassName, ariaLabel, children}: RouteLinkProps) {
  const {route, href, navigate} = useRouter();
  const current = sameTarget(to, route);
  const classes = [className, current ? activeClassName : undefined].filter(Boolean).join(' ');

  const onClick = (event: MouseEvent<HTMLAnchorElement>) => {
    if (!isPlainClick(event)) {
      return;
    }
    event.preventDefault();
    if (!current) {
      void navigate({to});
    }
  };

  return (
    <a
      href={href(to)}
      className={classes || undefined}
      aria-label={ariaLabel}
      aria-current={current ? 'page' : undefined}
      onClick={onClick}>
      {children}
    </a>
  );
}
