import {describe, expect, it, vi} from 'vitest';
import {DEFAULT_EMBED_BASE_URL, HOST_EVENT, NAVIGATION_OUTCOME, ROOT_BASE_URL, ROUTE_ID, ROUTING_MODE} from './constants';
import {createHistory, createHostBridge, defaultEmbedBaseUrl, routingMode} from './hostBridge';

describe('createHostBridge', () => {
  it('dispatches composed, bubbling events on the element', () => {
    const element = document.createElement('div');
    const bridge = createHostBridge(element);
    const onRoute = vi.fn();
    const onDirty = vi.fn();
    const onComplete = vi.fn();
    element.addEventListener(HOST_EVENT.ROUTE_CHANGE, onRoute);
    element.addEventListener(HOST_EVENT.DIRTY_CHANGE, onDirty);
    element.addEventListener(HOST_EVENT.ONBOARDING_COMPLETE, onComplete);

    bridge.onRouteChange({id: ROUTE_ID.DASHBOARD, path: '/nhsnlink/onboarding'});
    bridge.onDirtyChange(true);
    bridge.onOnboardingComplete();

    const routeEvent = onRoute.mock.calls[0][0] as CustomEvent;
    expect(routeEvent.detail).toEqual({id: ROUTE_ID.DASHBOARD, path: '/nhsnlink/onboarding'});
    expect(routeEvent.bubbles && routeEvent.composed).toBe(true);
    expect((onDirty.mock.calls[0][0] as CustomEvent).detail).toEqual({dirty: true});
    expect(onComplete).toHaveBeenCalledTimes(1);
  });

  it('answers the host before the component has mounted', async () => {
    const bridge = createHostBridge(document.createElement('div'));
    await expect(bridge.navigate('/nhsnlink/home')).resolves.toBe(NAVIGATION_OUTCOME.IGNORED);
    await expect(bridge.canLeave()).resolves.toBe(true);
  });

  it('forwards to the mounted router', async () => {
    const bridge = createHostBridge(document.createElement('div'));
    const canLeave = vi.fn().mockResolvedValue(false);
    const navigate = vi.fn().mockResolvedValue(NAVIGATION_OUTCOME.BLOCKED);
    bridge.handle.current = {navigate, canLeave};

    await expect(bridge.navigate('/nhsnlink/home')).resolves.toBe(NAVIGATION_OUTCOME.BLOCKED);
    await expect(bridge.canLeave()).resolves.toBe(false);
    expect(navigate).toHaveBeenCalledWith('/nhsnlink/home');
  });
});

describe('routingMode', () => {
  it.each([
    [null, ROUTING_MODE.HASH],
    ['', ROUTING_MODE.HASH],
    ['hash', ROUTING_MODE.HASH],
    ['unexpected', ROUTING_MODE.HASH],
    ['path', ROUTING_MODE.PATH],
    ['memory', ROUTING_MODE.MEMORY]
  ])('reads %j as %s', (attribute, mode) => {
    expect(routingMode(attribute)).toBe(mode);
  });
});

describe('defaultEmbedBaseUrl', () => {
  it.each([
    [ROUTING_MODE.HASH, ROOT_BASE_URL],
    [ROUTING_MODE.PATH, DEFAULT_EMBED_BASE_URL],
    [ROUTING_MODE.MEMORY, DEFAULT_EMBED_BASE_URL]
  ])('is %j for %s routing', (mode, base) => {
    expect(defaultEmbedBaseUrl(mode)).toBe(base);
  });
});

describe('createHistory', () => {
  it('starts memory routing at the base and leaves the window URL alone', () => {
    window.history.replaceState({}, '', '/host/page');
    const history = createHistory(ROUTING_MODE.MEMORY, '/nhsnlink');

    history.push('/nhsnlink/onboarding');

    expect(history.pathname()).toBe('/nhsnlink/onboarding');
    expect(window.location.pathname).toBe('/host/page');
  });

  it('reads the window URL in path mode', () => {
    window.history.replaceState({}, '', '/nhsnlink/welcome');
    expect(createHistory(ROUTING_MODE.PATH, '/nhsnlink').pathname()).toBe('/nhsnlink/welcome');
  });

  it('reads the fragment in hash mode and leaves the pathname alone', () => {
    window.history.replaceState({}, '', '/ps1500/show.action#/onboarding');
    const history = createHistory(ROUTING_MODE.HASH, ROOT_BASE_URL);

    history.push('/onboarding/facility');

    expect(history.pathname()).toBe('/onboarding/facility');
    expect(window.location.pathname).toBe('/ps1500/show.action');
  });
});
