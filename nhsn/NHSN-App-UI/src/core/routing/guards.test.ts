import {describe, expect, it} from 'vitest';
import type {Capabilities, OnboardingTaskKey, OnboardingTaskState, TaskDisplayStatus, UserInfoResponse} from '../api/contracts';
import {REDIRECT_LOOP_MESSAGE, ROUTE_AREA, ROUTE_ID, ROUTE_KIND, SESSION_BLOCK, type RouteId} from './constants';
import {resolve, sessionGuard} from './guards';
import {routeTable, type GuardContext} from './routes';

const BASE_USER: UserInfoResponse = {
  accessState: 'Allowed',
  email: 'admin@example.invalid',
  name: 'Admin',
  isFacilityAdmin: true,
  isOnboarded: false,
  hasFacility: true,
  facilityId: 'FAC-1',
  groups: [],
  availableNavigation: []
};

const REVISIT: Capabilities = {
  patientListWithNames: false,
  fhirConnectionProbe: false,
  sftpFileListing: false,
  onboardingRevisit: true,
  hslocLocationDisplayUpdate: false
};

function tasks(statuses: Partial<Record<OnboardingTaskKey, TaskDisplayStatus>>): OnboardingTaskState[] {
  return Object.entries(statuses).map(([key, status]) => ({key: key as OnboardingTaskKey, status}));
}

const STAGE_2: OnboardingTaskKey[] = ['Hsloc', 'Encounter', 'Poi', 'Identity', 'Mrn'];
const all = (status: TaskDisplayStatus, keys: OnboardingTaskKey[]) => Object.fromEntries(keys.map(key => [key, status]));

const STATES: Record<string, GuardContext> = {
  fresh: {user: BASE_USER, tasks: tasks({Facility: 'NotAvailable', Server: 'NotAvailable'})},
  returning: {user: {...BASE_USER, vendor: 'Epic'}, tasks: tasks({Facility: 'InProgress', Server: 'NotAvailable'})},
  step1Done: {
    user: {...BASE_USER, vendor: 'Epic'},
    tasks: tasks({Facility: 'Complete', Server: 'Complete', ...all('Ready', STAGE_2), Test: 'NotAvailable'})
  },
  steps12Done: {
    user: {...BASE_USER, vendor: 'Epic'},
    tasks: tasks({Facility: 'Complete', Server: 'Complete', ...all('Complete', STAGE_2), Test: 'Ready'})
  },
  allDone: {user: {...BASE_USER, vendor: 'Epic', isOnboarded: true}, tasks: tasks({Facility: 'Complete', Server: 'Complete'})}
};

const lands = (id: RouteId, context: GuardContext, params?: Record<string, string>) =>
  resolve(params ? {id, params} : {id}, context).target.id;

describe('resolve: where each route lands in each prototype state', () => {
  it.each<[string, RouteId, RouteId]>([
    ['fresh', ROUTE_ID.ROOT, ROUTE_ID.WELCOME],
    ['fresh', ROUTE_ID.WELCOME, ROUTE_ID.WELCOME],
    ['fresh', ROUTE_ID.DASHBOARD, ROUTE_ID.DASHBOARD],
    ['fresh', ROUTE_ID.FACILITY, ROUTE_ID.DASHBOARD],
    ['fresh', ROUTE_ID.SERVER, ROUTE_ID.DASHBOARD],
    ['fresh', ROUTE_ID.HOME, ROUTE_ID.WELCOME],
    ['returning', ROUTE_ID.ROOT, ROUTE_ID.DASHBOARD],
    ['returning', ROUTE_ID.FACILITY, ROUTE_ID.FACILITY],
    ['returning', ROUTE_ID.SERVER, ROUTE_ID.DASHBOARD],
    ['returning', ROUTE_ID.CONFIGURATION, ROUTE_ID.DASHBOARD],
    ['step1Done', ROUTE_ID.SERVER, ROUTE_ID.SERVER],
    ['step1Done', ROUTE_ID.FACILITY, ROUTE_ID.FACILITY],
    ['returning', ROUTE_ID.HSLOC, ROUTE_ID.DASHBOARD],
    ['returning', ROUTE_ID.ENCOUNTER, ROUTE_ID.DASHBOARD],
    ['step1Done', ROUTE_ID.HSLOC, ROUTE_ID.HSLOC],
    ['step1Done', ROUTE_ID.ENCOUNTER, ROUTE_ID.ENCOUNTER],
    ['steps12Done', ROUTE_ID.ROOT, ROUTE_ID.DASHBOARD],
    ['allDone', ROUTE_ID.ROOT, ROUTE_ID.HOME],
    ['allDone', ROUTE_ID.DASHBOARD, ROUTE_ID.HOME],
    ['allDone', ROUTE_ID.FACILITY, ROUTE_ID.HOME],
    ['allDone', ROUTE_ID.CONFIGURATION, ROUTE_ID.CONFIGURATION]
  ])('%s: %s lands on %s', (state, id, expected) => {
    expect(lands(id, STATES[state])).toBe(expected);
  });
});

describe('resolve: guards', () => {
  it('explains a locked task with its "Requires" copy and marks the move as a redirect', () => {
    expect(resolve({id: ROUTE_ID.SERVER}, STATES.returning)).toEqual({
      target: {id: ROUTE_ID.DASHBOARD},
      redirected: true,
      notice: 'onboarding:dashboard.requires.server'
    });
  });

  it('allows a route that needs no redirect', () => {
    expect(resolve({id: ROUTE_ID.FACILITY}, STATES.returning)).toEqual({target: {id: ROUTE_ID.FACILITY}, redirected: false});
  });

  it('locks a task by the same rules as the Dashboard, whatever status the row carries', () => {
    const mockLike: GuardContext = {user: {...BASE_USER, vendor: 'Epic'}, tasks: tasks({Facility: 'InProgress', Server: 'Ready'})};
    expect(resolve({id: ROUTE_ID.SERVER}, mockLike).notice).toBe('onboarding:dashboard.requires.server');
  });

  it('leaves availability to the BFF while the task statuses are unknown', () => {
    expect(lands(ROUTE_ID.SERVER, {user: {...BASE_USER, vendor: 'Epic'}})).toBe(ROUTE_ID.SERVER);
  });

  it('lets an onboarded facility revisit onboarding with the capability', () => {
    const revisiting = {...STATES.allDone, user: {...STATES.allDone.user, capabilities: REVISIT}};
    expect(lands(ROUTE_ID.FACILITY, revisiting)).toBe(ROUTE_ID.FACILITY);
    expect(lands(ROUTE_ID.ROOT, revisiting)).toBe(ROUTE_ID.HOME);
  });

  it('sends a stage to its first open task with a screen', () => {
    expect(lands(ROUTE_ID.STAGE, STATES.returning, {n: '1'})).toBe(ROUTE_ID.FACILITY);
    expect(lands(ROUTE_ID.STAGE, STATES.step1Done, {n: '1'})).toBe(ROUTE_ID.DASHBOARD);
  });

  it('sends Step 2 to Map Location Codes, its first task with a screen', () => {
    expect(lands(ROUTE_ID.STAGE, STATES.step1Done, {n: '2'})).toBe(ROUTE_ID.HSLOC);
  });

  it('sends a stage with no built screen to the Dashboard', () => {
    expect(lands(ROUTE_ID.STAGE, STATES.steps12Done, {n: '3'})).toBe(ROUTE_ID.DASHBOARD);
  });

  it('falls back to the parent page for a stage that does not exist (G4)', () => {
    expect(lands(ROUTE_ID.STAGE, STATES.returning, {n: '9'})).toBe(ROUTE_ID.DASHBOARD);
    expect(lands(ROUTE_ID.STAGE, STATES.returning)).toBe(ROUTE_ID.DASHBOARD);
  });

  it('stops a redirect loop instead of hanging', () => {
    const looping = routeTable([
      {
        id: ROUTE_ID.ROOT,
        path: '/',
        kind: ROUTE_KIND.REDIRECT,
        area: ROUTE_AREA.ONBOARDING,
        redirect: () => ({id: ROUTE_ID.ROOT})
      }
    ]);
    expect(() => resolve({id: ROUTE_ID.ROOT}, STATES.fresh, looping)).toThrow(REDIRECT_LOOP_MESSAGE);
  });
});

describe('sessionGuard (G1)', () => {
  it.each([
    [{loading: true, error: false}, SESSION_BLOCK.LOADING],
    [{loading: false, error: true}, SESSION_BLOCK.ERROR],
    [{loading: false, error: false}, SESSION_BLOCK.NO_USER],
    [{loading: false, error: false, user: {...BASE_USER, accessState: 'MissingRequiredRole' as const}}, SESSION_BLOCK.MISSING_ROLE],
    [{loading: false, error: false, user: {...BASE_USER, accessState: 'MissingFacility' as const}}, SESSION_BLOCK.MISSING_FACILITY],
    [{loading: false, error: false, user: {...BASE_USER, hasFacility: false}}, SESSION_BLOCK.MISSING_FACILITY]
  ])('blocks %j with %s', (state, block) => {
    expect(sessionGuard(state)).toBe(block);
  });

  it('lets an allowed user through', () => {
    expect(sessionGuard({loading: false, error: false, user: BASE_USER})).toBeUndefined();
  });
});
