import type {UserInfoResponse} from '../api/contracts';
import {
  GUARD_DECISION,
  MAX_REDIRECT_HOPS,
  REDIRECT_LOOP_MESSAGE,
  ROUTE_AREA,
  ROUTE_ID,
  ROUTE_KIND,
  SESSION_BLOCK,
  type SessionBlock
} from './constants';
import {getRoute, ROUTE_TABLE, routeTaskStatus, type GuardContext, type RouteDef, type RouteTable, type RouteTarget} from './routes';
import {TASK_STATUS} from '../shared/appConstants';

export type GuardDecision = {kind: typeof GUARD_DECISION.ALLOW} | {kind: typeof GUARD_DECISION.REDIRECT; to: RouteTarget; notice?: string};

type Guard = (route: RouteDef, target: RouteTarget, context: GuardContext) => GuardDecision;

const ALLOW: GuardDecision = {kind: GUARD_DECISION.ALLOW};

export interface SessionState {
  loading: boolean;
  error: boolean;
  user?: UserInfoResponse;
}

/** G1. Runs before the router mounts: no route resolves without a user who may use the component. */
export function sessionGuard({loading, error, user}: SessionState): SessionBlock | undefined {
  if (loading) {
    return SESSION_BLOCK.LOADING;
  }
  if (error) {
    return SESSION_BLOCK.ERROR;
  }
  if (!user) {
    return SESSION_BLOCK.NO_USER;
  }
  if (user.accessState === 'MissingRequiredRole') {
    return SESSION_BLOCK.MISSING_ROLE;
  }
  if (user.accessState === 'MissingFacility' || !user.hasFacility) {
    return SESSION_BLOCK.MISSING_FACILITY;
  }
  return undefined;
}

/** G2. Onboarding is a one-way door unless the facility may revisit it; tasks need an EHR first. */
export const lifecycleGuard: Guard = (route, _target, {user}) => {
  if (route.area === ROUTE_AREA.APP && !user.isOnboarded) {
    return {kind: GUARD_DECISION.REDIRECT, to: {id: ROUTE_ID.ROOT}};
  }
  const revisit = Boolean(user.capabilities?.onboardingRevisit);
  if (route.area === ROUTE_AREA.ONBOARDING && user.isOnboarded && !revisit) {
    return {kind: GUARD_DECISION.REDIRECT, to: {id: ROUTE_ID.HOME}};
  }
  if (route.kind === ROUTE_KIND.TASK && !user.vendor) {
    return {kind: GUARD_DECISION.REDIRECT, to: {id: ROUTE_ID.DASHBOARD}};
  }
  return ALLOW;
};

/**
 * G3. A task the Dashboard shows as "Not available" sends the user there with its "Requires" copy. Same
 * rules as the Dashboard (taskStatusFor); while the task rows are unknown it allows, and the BFF decides.
 */
export const availabilityGuard: Guard = (route, _target, context) => {
  if (!route.task || routeTaskStatus(route.task, context) !== TASK_STATUS.LOCKED) {
    return ALLOW;
  }
  return {kind: GUARD_DECISION.REDIRECT, to: {id: ROUTE_ID.DASHBOARD}, notice: `onboarding:dashboard.requires.${route.task}`};
};

/** G4. A param that no longer resolves falls back to the parent page. */
export const paramsGuard: Guard = (route, target) => {
  const checks = Object.entries(route.params ?? {});
  const valid = checks.every(([name, isValid]) => {
    const value = target.params?.[name];
    return value !== undefined && isValid(value);
  });
  return valid ? ALLOW : {kind: GUARD_DECISION.REDIRECT, to: {id: route.parent ?? ROUTE_ID.ROOT}};
};

const ROUTE_GUARDS: readonly Guard[] = [lifecycleGuard, availabilityGuard, paramsGuard];

function firstRedirect(route: RouteDef, target: RouteTarget, context: GuardContext) {
  for (const guard of ROUTE_GUARDS) {
    const decision = guard(route, target, context);
    if (decision.kind === GUARD_DECISION.REDIRECT) {
      return decision;
    }
  }
  return undefined;
}

export interface Resolution {
  target: RouteTarget;
  redirected: boolean;
  notice?: string;
}

/** Runs G2-G4 and redirect routes until a route is allowed. Throws if the redirects loop. */
export function resolve(requested: RouteTarget, context: GuardContext, table: RouteTable = ROUTE_TABLE): Resolution {
  let target = requested;
  let notice: string | undefined;

  for (let hop = 0; hop <= MAX_REDIRECT_HOPS; hop += 1) {
    const route = getRoute(target.id, table);
    const decision = firstRedirect(route, target, context);
    if (decision) {
      notice ??= decision.notice;
      target = decision.to;
      continue;
    }
    if (route.kind === ROUTE_KIND.REDIRECT && route.redirect) {
      target = route.redirect(target, context);
      continue;
    }
    return {target, redirected: hop > 0, notice};
  }
  throw new Error(REDIRECT_LOOP_MESSAGE);
}
