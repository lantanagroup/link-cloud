import {beforeEach, describe, expect, it} from 'vitest';
import {buildStepPath, parseStepPath, readRoutePath, writeRoutePath} from './navigation';

/**
 * Embedded, popstate also fires for the host's own navigation, so "is this
 * path ours?" has to be answered precisely — a false positive moves the
 * wizard when the NHSN App changes its own route.
 */
describe('parseStepPath', () => {
  it('parses a step under the mounted base', () => {
    expect(parseStepPath('/nhsnlink/onboarding/fhir', '/nhsnlink')).toEqual({stepId: 'fhir'});
  });

  it('parses a sub-view with its id', () => {
    expect(parseStepPath('/nhsnlink/onboarding/report-results/detail/R-1', '/nhsnlink')).toEqual({
      stepId: 'report-results',
      view: {stepId: 'report-results', view: 'detail', params: {id: 'R-1'}}
    });
  });

  it('returns undefined for a host path outside our base', () => {
    expect(parseStepPath('/patient-safety/dashboard', '/nhsnlink')).toBeUndefined();
  });

  it('returns undefined for our base but not our route', () => {
    expect(parseStepPath('/nhsnlink/configuration', '/nhsnlink')).toBeUndefined();
  });

  it('returns undefined for an unknown step id rather than guessing', () => {
    expect(parseStepPath('/nhsnlink/onboarding/typo', '/nhsnlink')).toBeUndefined();
  });

  it('handles a root base', () => {
    expect(parseStepPath('/onboarding/welcome', '/')).toEqual({stepId: 'welcome'});
  });
});

describe('buildStepPath', () => {
  it('round-trips a step', () => {
    const path = buildStepPath({stepId: 'census'}, '/nhsnlink');
    expect(path).toBe('/nhsnlink/onboarding/census');
    expect(parseStepPath(path, '/nhsnlink')).toEqual({stepId: 'census'});
  });

  it('round-trips a sub-view', () => {
    const target = {
      stepId: 'report-results' as const,
      view: {stepId: 'report-results' as const, view: 'detail', params: {id: 'R 1'}}
    };
    const path = buildStepPath(target, '/nhsnlink');
    expect(parseStepPath(path, '/nhsnlink')).toEqual(target);
  });
});

/**
 * Embedded, the NHSN App serves us at `/<module>/<action>` and its navigation
 * uses relative links. Hash mode must leave that pathname (and its query) as
 * served, whatever the module, and carry our route in the fragment.
 */
describe('hash routing', () => {
  const hostPath = '/ps1500/showNHSNLinkAppExternalLink.action';

  beforeEach(() => {
    window.history.replaceState({}, '', `${hostPath}?module=ps`);
  });

  it('reads an empty fragment as the root route', () => {
    expect(readRoutePath('hash')).toBe('/');
  });

  it('writes the route to the fragment and keeps the host pathname and query', () => {
    writeRoutePath('/onboarding/fhir', 'hash');

    expect(window.location.pathname).toBe(hostPath);
    expect(window.location.search).toBe('?module=ps');
    expect(window.location.hash).toBe('#/onboarding/fhir');
    expect(parseStepPath(readRoutePath('hash'), '/')).toEqual({stepId: 'fhir'});
  });

  it('works under any module prefix', () => {
    window.history.replaceState({}, '', '/ltc1234/showNHSNLinkAppExternalLink.action');
    writeRoutePath('/onboarding/census', 'hash');

    expect(window.location.pathname).toBe('/ltc1234/showNHSNLinkAppExternalLink.action');
    expect(window.location.hash).toBe('#/onboarding/census');
  });

  it('does not push a history entry for the route it is already on', () => {
    writeRoutePath('/onboarding/fhir', 'hash');
    const length = window.history.length;

    writeRoutePath('/onboarding/fhir', 'hash');

    expect(window.history.length).toBe(length);
  });

  it('treats a host in-page anchor as not ours', () => {
    window.history.replaceState({}, '', `${hostPath}#main-content`);

    expect(readRoutePath('hash')).toBeUndefined();
    expect(parseStepPath(readRoutePath('hash'), '/')).toBeUndefined();
  });

  it('leaves the fragment alone in path mode', () => {
    window.history.replaceState({}, '', '/start#main-content');
    writeRoutePath('/onboarding/fhir', 'path');

    expect(window.location.pathname).toBe('/onboarding/fhir');
    expect(readRoutePath('path')).toBe('/onboarding/fhir');
  });
});
