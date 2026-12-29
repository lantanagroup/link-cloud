import React, {createContext, useCallback, useContext, useEffect, useImperativeHandle, useMemo, useRef, useState} from 'react';
import {useQueryClient} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import type {OnboardingTaskState, UserInfoResponse} from '../api/contracts';
import {NHSNLoadingIndicator} from '../fields';
import {useNotifications} from '../notifications/NotificationProvider';
import {useStableCallback} from '../onboarding/StepChrome';
import {useOnboardingTasks} from '../onboarding/useOnboardingTasks';
import {ONBOARDING_TASKS_QUERY_KEY} from '../shared/appConstants';
import {NAVIGATION_OUTCOME, NAVIGATION_SOURCE, ROUTE_ID, type NavigationOutcome, type NavigationSource} from './constants';
import {resolve} from './guards';
import type {HistoryAdapter} from './history';
import {historyAction, writeHistory} from './historyAction';
import {build, ownPath, parse} from './paths';
import {getRoute, sameTarget, type GuardContext, type RouteTarget} from './routes';

export interface NavigateIntent {
  to: RouteTarget | string;
  source?: NavigationSource;
  replace?: boolean;
}

export interface LeaveGuard {
  leave: () => Promise<boolean>;
  /** True while `leave` is waiting for the user's answer. */
  isAsking?: () => boolean;
}

export interface RouteChange {
  id: RouteTarget['id'];
  params?: RouteTarget['params'];
  path: string;
}

export interface RouterHandle {
  navigate: (path: string) => Promise<NavigationOutcome>;
  canLeave: () => Promise<boolean>;
}

interface RouterContextValue {
  route: RouteTarget;
  navigating: boolean;
  navigate: (intent: NavigateIntent) => Promise<NavigationOutcome>;
  href: (target: RouteTarget) => string;
  registerLeaveGuard: (guard: LeaveGuard) => () => void;
  setDirty: (dirty: boolean) => void;
}

const RouterContext = createContext<RouterContextValue | null>(null);

export function useRouter(): RouterContextValue {
  const value = useContext(RouterContext);
  if (!value) {
    throw new Error('useRouter used outside RouterProvider');
  }
  return value;
}

/** Registers the screen's leave guard and reports whether it holds unsaved edits. */
export function useLeaveGuard(leave: () => Promise<boolean>, dirty: boolean, isAsking?: () => boolean) {
  const {registerLeaveGuard, setDirty} = useRouter();
  const stableLeave = useStableCallback(leave);
  const stableIsAsking = useStableCallback(() => isAsking?.() ?? false);
  useEffect(
    () => registerLeaveGuard({leave: stableLeave, isAsking: stableIsAsking}),
    [registerLeaveGuard, stableLeave, stableIsAsking]
  );
  useEffect(() => {
    setDirty(dirty);
    return () => setDirty(false);
  }, [dirty, setDirty]);
}

export interface RouterProviderProps {
  baseUrl: string;
  history: HistoryAdapter;
  user: UserInfoResponse;
  onRouteChange?: (change: RouteChange) => void;
  onDirtyChange?: (dirty: boolean) => void;
  handleRef?: React.Ref<RouterHandle>;
  children: React.ReactNode;
}

/**
 * The one place the component navigates. `navigate()` resolves the guards, runs the leave guard,
 * then commits: state, history (push for a click, replace for a redirect, nothing for Back/Forward),
 * a screen-reader announcement and the host's route-change callback.
 */
export function RouterProvider({baseUrl, history, user, onRouteChange, onDirtyChange, handleRef, children}: RouterProviderProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const queryClient = useQueryClient();
  const {notifyInfo} = useNotifications();
  const [route, setRoute] = useState<RouteTarget>();
  const [navigating, setNavigating] = useState(false);
  const [dirty, setDirtyState] = useState(false);
  const [announcement, setAnnouncement] = useState('');
  const currentRef = useRef<RouteTarget>();
  const lockRef = useRef(false);
  const leaveGuardRef = useRef<LeaveGuard | null>(null);

  const tasks = useOnboardingTasks();
  const ready = !tasks.isPending;

  const readContext = useCallback(
    (): GuardContext => ({user, tasks: queryClient.getQueryData<OnboardingTaskState[]>(ONBOARDING_TASKS_QUERY_KEY)}),
    [user, queryClient]
  );

  const commit = (target: RouteTarget, source: NavigationSource, owned: boolean, redirected: boolean, replace: boolean) => {
    const path = build(target, baseUrl);
    const changed = !sameTarget(target, currentRef.current);
    writeHistory(history, path, historyAction({source, owned, redirected, replace, changed}));
    currentRef.current = target;
    if (!changed) {
      return;
    }
    setRoute(target);
    const titleKey = getRoute(target.id).titleKey;
    setAnnouncement(titleKey ? t(titleKey) : '');
    onRouteChange?.({id: target.id, params: target.params, path});
  };

  const leaveCurrent = async (): Promise<boolean> => {
    const guard = leaveGuardRef.current;
    if (!guard) {
      return true;
    }
    lockRef.current = true;
    setNavigating(true);
    try {
      return await guard.leave();
    } finally {
      lockRef.current = false;
      setNavigating(false);
    }
  };

  const navigate = useStableCallback(
    async ({to, source = NAVIGATION_SOURCE.USER, replace = false}: NavigateIntent): Promise<NavigationOutcome> => {
      // Back and Forward can't be held while a guard waits on the user: the address has already changed.
      const abandonsQuestion = source === NAVIGATION_SOURCE.POP && leaveGuardRef.current?.isAsking?.() === true;
      if (lockRef.current && !abandonsQuestion) {
        return NAVIGATION_OUTCOME.BLOCKED;
      }
      const owned = typeof to !== 'string' || ownPath(to, baseUrl) !== undefined;
      if (!owned && source !== NAVIGATION_SOURCE.INITIAL) {
        return NAVIGATION_OUTCOME.IGNORED;
      }
      const parsed = typeof to === 'string' ? parse(to, baseUrl) : to;
      const requested = parsed ?? {id: ROUTE_ID.ROOT};
      const unknownPath = parsed === undefined;

      const leaving = currentRef.current && !sameTarget(resolve(requested, readContext()).target, currentRef.current);
      if (leaving && source !== NAVIGATION_SOURCE.POP && !(await leaveCurrent())) {
        return NAVIGATION_OUTCOME.BLOCKED;
      }

      const resolution = resolve(requested, readContext());
      commit(resolution.target, source, owned, resolution.redirected || unknownPath, replace);
      if (resolution.notice) {
        notifyInfo(t(resolution.notice));
      }
      return NAVIGATION_OUTCOME.COMMITTED;
    }
  );

  const canLeave = useStableCallback(() => leaveCurrent());

  const started = useRef(false);
  useEffect(() => {
    if (!ready || started.current) {
      return;
    }
    started.current = true;
    void navigate({to: history.pathname(), source: NAVIGATION_SOURCE.INITIAL});
  }, [ready, history, navigate]);

  useEffect(
    () => history.listen(pathname => void navigate({to: pathname, source: NAVIGATION_SOURCE.POP})),
    [history, navigate]
  );

  const unsaved = dirty || navigating;
  useEffect(() => {
    if (!unsaved) {
      return;
    }
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    window.addEventListener('beforeunload', warn);
    return () => window.removeEventListener('beforeunload', warn);
  }, [unsaved]);

  const reportedDirty = useRef(false);
  useEffect(() => {
    if (reportedDirty.current !== unsaved) {
      reportedDirty.current = unsaved;
      onDirtyChange?.(unsaved);
    }
  }, [unsaved, onDirtyChange]);

  useImperativeHandle(
    handleRef,
    () => ({navigate: path => navigate({to: path, source: NAVIGATION_SOURCE.HOST}), canLeave}),
    [navigate, canLeave]
  );

  const registerLeaveGuard = useCallback((guard: LeaveGuard) => {
    leaveGuardRef.current = guard;
    return () => {
      if (leaveGuardRef.current === guard) {
        leaveGuardRef.current = null;
      }
    };
  }, []);

  const href = useCallback((target: RouteTarget) => history.href(build(target, baseUrl)), [history, baseUrl]);

  const value = useMemo<RouterContextValue | null>(
    () => (route ? {route, navigating, navigate, href, registerLeaveGuard, setDirty: setDirtyState} : null),
    [route, navigating, navigate, href, registerLeaveGuard]
  );

  return (
    <>
      {value ? <RouterContext.Provider value={value}>{children}</RouterContext.Provider> : <NHSNLoadingIndicator />}
      <div className="nhsn-link__visually-hidden" role="status">
        {announcement}
      </div>
    </>
  );
}
