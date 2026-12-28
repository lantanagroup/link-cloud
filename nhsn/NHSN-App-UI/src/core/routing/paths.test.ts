import {describe, expect, it} from 'vitest';
import {ROUTE_ID} from './constants';
import {build, normalizeBaseUrl, ownPath, parse} from './paths';
import {ROUTES} from './routes';

const BASE = '/nhsnlink';

describe('ownPath', () => {
  it.each([
    ['/nhsnlink', '/'],
    ['/nhsnlink/', '/'],
    ['/nhsnlink/onboarding/server', '/onboarding/server']
  ])('treats %s as ours', (pathname, rest) => {
    expect(ownPath(pathname, BASE)).toBe(rest);
  });

  it.each(['/patient-safety/dashboard', '/nhsnlinkx/onboarding', '/'])('leaves the host path %s alone', pathname => {
    expect(ownPath(pathname, BASE)).toBeUndefined();
  });

  it('owns every path under a root base', () => {
    expect(ownPath('/anything', '/')).toBe('/anything');
  });
});

describe('normalizeBaseUrl', () => {
  it.each([
    ['', '/'],
    ['/', '/'],
    ['nhsnlink', '/nhsnlink'],
    ['/nhsnlink/', '/nhsnlink']
  ])('normalizes %j to %s', (input, expected) => {
    expect(normalizeBaseUrl(input)).toBe(expected);
  });
});

describe('parse', () => {
  it.each([
    ['/nhsnlink', ROUTE_ID.ROOT],
    ['/nhsnlink/onboarding/welcome', ROUTE_ID.WELCOME],
    ['/nhsnlink/onboarding', ROUTE_ID.DASHBOARD],
    ['/nhsnlink/onboarding/facility', ROUTE_ID.FACILITY],
    ['/nhsnlink/onboarding/server/', ROUTE_ID.SERVER],
    ['/nhsnlink/onboarding/hsloc', ROUTE_ID.HSLOC],
    ['/nhsnlink/onboarding/encounter', ROUTE_ID.ENCOUNTER],
    ['/nhsnlink/onboarding/poi', ROUTE_ID.POI],
    ['/nhsnlink/onboarding/summary', ROUTE_ID.SUMMARY]
  ])('parses %s', (pathname, id) => {
    expect(parse(pathname, BASE)).toEqual({id});
  });

  it('reads a route param', () => {
    expect(parse('/nhsnlink/onboarding/stage/2', BASE)).toEqual({id: ROUTE_ID.STAGE, params: {n: '2'}});
  });

  it('returns undefined for an unknown route under the base rather than guessing', () => {
    expect(parse('/nhsnlink/onboarding/typo', BASE)).toBeUndefined();
  });

  it('reads the mapping tasks only under /onboarding, not from the root of the base', () => {
    expect(parse('/nhsnlink/hsloc', BASE)).toBeUndefined();
    expect(parse('/nhsnlink/encounter', BASE)).toBeUndefined();
  });

  it('reads Welcome only under /onboarding', () => {
    expect(parse('/nhsnlink/welcome', BASE)).toBeUndefined();
  });

  it('returns undefined for a host path', () => {
    expect(parse('/patient-safety/onboarding', BASE)).toBeUndefined();
  });

  it('returns undefined for a malformed escape', () => {
    expect(parse('/nhsnlink/onboarding/stage/%E0%A4%A', BASE)).toBeUndefined();
  });
});

describe('build', () => {
  it.each(ROUTES.filter(route => !route.params).map(route => route.id))('round-trips %s', id => {
    expect(parse(build({id}, BASE), BASE)).toEqual({id});
  });

  it('builds the base itself for the root', () => {
    expect(build({id: ROUTE_ID.ROOT}, BASE)).toBe(BASE);
    expect(build({id: ROUTE_ID.ROOT}, '/')).toBe('/');
  });

  it('encodes and round-trips a param', () => {
    const target = {id: ROUTE_ID.STAGE, params: {n: '1 2'}};
    const path = build(target, BASE);
    expect(path).toBe('/nhsnlink/onboarding/stage/1%202');
    expect(parse(path, BASE)).toEqual(target);
  });

  it('builds under a root base without a double slash', () => {
    expect(build({id: ROUTE_ID.DASHBOARD}, '/')).toBe('/onboarding');
  });

  it('builds Welcome under /onboarding', () => {
    expect(build({id: ROUTE_ID.WELCOME}, BASE)).toBe('/nhsnlink/onboarding/welcome');
    expect(build({id: ROUTE_ID.WELCOME}, '/')).toBe('/onboarding/welcome');
  });
});
