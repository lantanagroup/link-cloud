import {afterEach, describe, expect, it, vi} from 'vitest';
import {createHashHistory, createMemoryHistory, createPathHistory} from './history';

const HOST_PAGE = '/ps1500/showNHSNLinkAppExternalLink.action';
const HOST_QUERY = '?module=ps1500';

function openHostPage(fragment = '') {
  window.history.replaceState({}, '', `${HOST_PAGE}${HOST_QUERY}${fragment}`);
}

describe('createHashHistory', () => {
  afterEach(() => openHostPage());

  it.each([
    ['', '/'],
    ['#', '/'],
    ['#/onboarding/facility', '/onboarding/facility'],
    ['#main', '/']
  ])('reads the fragment %j as %j', (fragment, route) => {
    openHostPage(fragment);
    expect(createHashHistory().pathname()).toBe(route);
  });

  it('pushes and replaces only the fragment, keeping the host pathname and query', () => {
    openHostPage('#/onboarding');
    const history = createHashHistory();
    const lengthBefore = window.history.length;

    history.push('/onboarding/facility');
    expect(window.location.pathname).toBe(HOST_PAGE);
    expect(window.location.search).toBe(HOST_QUERY);
    expect(window.location.hash).toBe('#/onboarding/facility');
    expect(window.history.length).toBe(lengthBefore + 1);

    history.replace('/onboarding/server');
    expect(window.location.pathname).toBe(HOST_PAGE);
    expect(window.location.hash).toBe('#/onboarding/server');
    expect(window.history.length).toBe(lengthBefore + 1);
  });

  it('reports Back/Forward to a route and ignores the host anchor', () => {
    const onPop = vi.fn();
    const stop = createHashHistory().listen(onPop);

    openHostPage('#/onboarding/facility');
    window.dispatchEvent(new PopStateEvent('popstate'));
    openHostPage('#main');
    window.dispatchEvent(new PopStateEvent('popstate'));
    stop();
    openHostPage('#/onboarding');
    window.dispatchEvent(new PopStateEvent('popstate'));

    expect(onPop.mock.calls).toEqual([['/onboarding/facility']]);
  });

  it('links with a fragment-only href, so a new tab opens the host page', () => {
    expect(createHashHistory().href('/onboarding/facility')).toBe('#/onboarding/facility');
  });
});

describe('href in path and memory history', () => {
  it('is the path itself', () => {
    expect(createPathHistory().href('/nhsnlink/onboarding')).toBe('/nhsnlink/onboarding');
    expect(createMemoryHistory('/nhsnlink').href('/nhsnlink/onboarding')).toBe('/nhsnlink/onboarding');
  });
});
