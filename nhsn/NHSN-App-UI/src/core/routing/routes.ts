import type {OnboardingTaskState, UserInfoResponse} from '../api/contracts';
import type {TaskStatus} from '../fields';
import {isOpenStatus, type TaskId} from '../onboarding/taskSteps';
import {taskStatusFor} from '../onboarding/taskProgress';
import type {StepId} from '../onboarding/types';
import {HELP_STEP_TASKS, ONBOARDING_STATUS, ONBOARDING_STEP_NUMBERS, STEP_ID, TASK_KEY, TASK_STATUS} from '../shared/appConstants';
import {ROUTE_ID, ROUTE_KIND, ROUTE_PARAM, ROUTE_PATH, type RouteId, type RouteKind} from './constants';

export interface RouteTarget {
  id: RouteId;
  params?: Readonly<Record<string, string>>;
}

export interface GuardContext {
  user: UserInfoResponse;
  tasks?: readonly OnboardingTaskState[];
}

export interface RouteDef {
  id: RouteId;
  path: string;
  kind: RouteKind;
  parent?: RouteId;
  titleKey?: string;
  step?: StepId;
  task?: TaskId;
  params?: Readonly<Record<string, (value: string) => boolean>>;
  /** Where a redirect route sends the user. */
  redirect?: (target: RouteTarget, context: GuardContext) => RouteTarget;
}

/** A task's status as the Dashboard shows it, so a URL never opens what the Dashboard shows as locked. */
export function routeTaskStatus(task: TaskId, {user, tasks}: GuardContext): TaskStatus | undefined {
  return taskStatusFor(tasks, Boolean(user.vendor), task);
}

/**
 * Whether the facility has saved any onboarding progress. The BFF's `onboardingStatus` is the
 * facility's own record: it leaves NotStarted on the first save, which is normally the EHR choice
 * on the Dashboard. Without it (an older BFF), any saved EHR or started Facility task counts.
 */
export function hasStartedOnboarding({user, tasks}: GuardContext): boolean {
  if (user.onboardingStatus) {
    return user.onboardingStatus !== ONBOARDING_STATUS.NOT_STARTED;
  }
  const facility = routeTaskStatus(TASK_KEY.FACILITY, {user, tasks});
  return Boolean(user.vendor) || facility === TASK_STATUS.PROGRESS || facility === TASK_STATUS.DONE;
}

/**
 * Where the component lands when the URL names no screen (first load, login, the host page with no
 * route): Welcome for a facility with no saved progress, the Dashboard for every other status,
 * Complete, Committing and CommitFailed included. A URL that names a screen is honoured instead, so
 * a refresh stays where the user was.
 */
function rootRedirect(_target: RouteTarget, context: GuardContext): RouteTarget {
  return {id: hasStartedOnboarding(context) ? ROUTE_ID.DASHBOARD : ROUTE_ID.WELCOME};
}

/** The first open task in the stage that has a screen; the Dashboard when there is none. */
function stageRedirect(target: RouteTarget, context: GuardContext): RouteTarget {
  const stageTasks = HELP_STEP_TASKS[Number(target.params?.[ROUTE_PARAM.STAGE])] ?? [];
  const open = stageTasks
    .map(taskId => ROUTES.find(route => route.task === taskId))
    .find(route => route?.task !== undefined && isOpenStatus(routeTaskStatus(route.task, context)));
  return {id: open?.id ?? ROUTE_ID.DASHBOARD};
}

const STAGE_NUMBERS: readonly string[] = ONBOARDING_STEP_NUMBERS.map(String);

export const ROUTES: readonly RouteDef[] = [
  {id: ROUTE_ID.ROOT, path: ROUTE_PATH.ROOT, kind: ROUTE_KIND.REDIRECT, redirect: rootRedirect},
  {
    id: ROUTE_ID.WELCOME,
    path: ROUTE_PATH.WELCOME,
    kind: ROUTE_KIND.PAGE,
    titleKey: 'onboarding:steps.welcome',
    step: STEP_ID.WELCOME
  },
  {
    id: ROUTE_ID.DASHBOARD,
    path: ROUTE_PATH.DASHBOARD,
    kind: ROUTE_KIND.PAGE,
    titleKey: 'onboarding:steps.dashboard',
    step: STEP_ID.DASHBOARD
  },
  {
    id: ROUTE_ID.STAGE,
    path: ROUTE_PATH.STAGE,
    kind: ROUTE_KIND.REDIRECT,
    parent: ROUTE_ID.DASHBOARD,
    params: {[ROUTE_PARAM.STAGE]: value => STAGE_NUMBERS.includes(value)},
    redirect: stageRedirect
  },
  {
    id: ROUTE_ID.FACILITY,
    path: ROUTE_PATH.FACILITY,
    kind: ROUTE_KIND.TASK,
    parent: ROUTE_ID.DASHBOARD,
    titleKey: 'onboarding:steps.facilityInfo',
    step: STEP_ID.FACILITY_INFO,
    task: TASK_KEY.FACILITY
  },
  {
    id: ROUTE_ID.SERVER,
    path: ROUTE_PATH.SERVER,
    kind: ROUTE_KIND.TASK,
    parent: ROUTE_ID.DASHBOARD,
    titleKey: 'onboarding:steps.fhir',
    step: STEP_ID.FHIR,
    task: TASK_KEY.SERVER
  },
  {
    id: ROUTE_ID.HSLOC,
    path: ROUTE_PATH.HSLOC,
    kind: ROUTE_KIND.TASK,
    parent: ROUTE_ID.DASHBOARD,
    titleKey: 'onboarding:steps.hsloc',
    step: STEP_ID.HSLOC,
    task: TASK_KEY.HSLOC
  },
  {
    id: ROUTE_ID.ENCOUNTER,
    path: ROUTE_PATH.ENCOUNTER,
    kind: ROUTE_KIND.TASK,
    parent: ROUTE_ID.DASHBOARD,
    titleKey: 'onboarding:steps.encounter',
    step: STEP_ID.ENCOUNTER,
    task: TASK_KEY.ENCOUNTER
  },
  {
    id: ROUTE_ID.POI,
    path: ROUTE_PATH.POI,
    kind: ROUTE_KIND.TASK,
    parent: ROUTE_ID.DASHBOARD,
    titleKey: 'onboarding:tasks.titles.Poi',
    task: TASK_KEY.POI
  },
  {
    id: ROUTE_ID.SUMMARY,
    path: ROUTE_PATH.SUMMARY,
    kind: ROUTE_KIND.PAGE,
    parent: ROUTE_ID.DASHBOARD,
    titleKey: 'onboarding:steps.summary',
    step: STEP_ID.SUMMARY
  }
];

export type RouteTable = ReadonlyMap<RouteId, RouteDef>;

export function routeTable(routes: readonly RouteDef[]): RouteTable {
  return new Map(routes.map(route => [route.id, route]));
}

export const ROUTE_TABLE: RouteTable = routeTable(ROUTES);

export function getRoute(id: RouteId, table: RouteTable = ROUTE_TABLE): RouteDef {
  const route = table.get(id);
  if (!route) {
    throw new Error(`Unknown route id: ${id}`);
  }
  return route;
}

/** The route that opens a task's screen; undefined while the screen is not built. */
export function routeForTask(task: TaskId): RouteId | undefined {
  return ROUTES.find(route => route.task === task)?.id;
}

/** The route that renders an onboarding step; screens still navigate by step id. */
export function routeForStep(stepId: StepId): RouteId | undefined {
  return ROUTES.find(route => route.step === stepId)?.id;
}

export function sameTarget(a: RouteTarget | undefined, b: RouteTarget | undefined): boolean {
  if (!a || !b) {
    return a === b;
  }
  const aParams = a.params ?? {};
  const bParams = b.params ?? {};
  const keys = new Set([...Object.keys(aParams), ...Object.keys(bParams)]);
  return a.id === b.id && [...keys].every(key => aParams[key] === bParams[key]);
}
