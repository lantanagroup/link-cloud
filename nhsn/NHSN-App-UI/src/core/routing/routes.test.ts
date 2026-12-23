import {describe, expect, it} from 'vitest';
import {STEP_ID} from '../shared/appConstants';
import {ROUTE_ID, ROUTE_KIND} from './constants';
import {getRoute, routeForStep, routeForTask, ROUTES, sameTarget} from './routes';

describe('route table', () => {
  it('maps every onboarding step to exactly one route', () => {
    expect(routeForStep(STEP_ID.WELCOME)).toBe(ROUTE_ID.WELCOME);
    expect(routeForStep(STEP_ID.DASHBOARD)).toBe(ROUTE_ID.DASHBOARD);
    expect(routeForStep(STEP_ID.FACILITY_INFO)).toBe(ROUTE_ID.FACILITY);
    expect(routeForStep(STEP_ID.FHIR)).toBe(ROUTE_ID.SERVER);
  });

  it('finds the route of a task with a screen, and none for a task without one', () => {
    expect(routeForTask('hsloc')).toBe(ROUTE_ID.HSLOC);
    expect(routeForTask('status')).toBeUndefined();
  });

  it('gives every rendered route a title to announce and every redirect a target', () => {
    for (const route of ROUTES) {
      if (route.kind === ROUTE_KIND.REDIRECT) {
        expect(route.redirect).toBeTypeOf('function');
      } else {
        expect(route.titleKey).toBeTypeOf('string');
      }
    }
  });

  it('gives every task route its task keys', () => {
    expect(ROUTES.filter(route => route.kind === ROUTE_KIND.TASK).every(route => route.task)).toBe(true);
  });

  it('throws on an unknown id rather than rendering nothing', () => {
    expect(() => getRoute('nope' as typeof ROUTE_ID.ROOT)).toThrow();
  });
});

describe('sameTarget', () => {
  it('compares ids and params', () => {
    expect(sameTarget({id: ROUTE_ID.DASHBOARD}, {id: ROUTE_ID.DASHBOARD, params: {}})).toBe(true);
    expect(sameTarget({id: ROUTE_ID.STAGE, params: {n: '1'}}, {id: ROUTE_ID.STAGE, params: {n: '2'}})).toBe(false);
    expect(sameTarget(undefined, {id: ROUTE_ID.DASHBOARD})).toBe(false);
  });
});
