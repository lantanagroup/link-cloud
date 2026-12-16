import {describe, expect, it, vi} from 'vitest';
import {HISTORY_ACTION, NAVIGATION_SOURCE} from './constants';
import {createMemoryHistory} from './history';
import {historyAction, writeHistory, type HistoryDecision} from './historyAction';

const click: HistoryDecision = {
  source: NAVIGATION_SOURCE.USER,
  owned: true,
  redirected: false,
  replace: false,
  changed: true
};

describe('historyAction', () => {
  it('pushes a user click', () => {
    expect(historyAction(click)).toBe(HISTORY_ACTION.PUSH);
  });

  it('pushes a host navigation', () => {
    expect(historyAction({...click, source: NAVIGATION_SOURCE.HOST})).toBe(HISTORY_ACTION.PUSH);
  });

  it('replaces when the caller asks', () => {
    expect(historyAction({...click, replace: true})).toBe(HISTORY_ACTION.REPLACE);
  });

  it('writes nothing when a click lands on the current route', () => {
    expect(historyAction({...click, changed: false})).toBe(HISTORY_ACTION.NONE);
  });

  it('replaces on the first resolution, so a deep link is corrected in place', () => {
    expect(historyAction({...click, source: NAVIGATION_SOURCE.INITIAL})).toBe(HISTORY_ACTION.REPLACE);
  });

  it('never re-pushes on Back/Forward, and replaces only a redirect', () => {
    expect(historyAction({...click, source: NAVIGATION_SOURCE.POP})).toBe(HISTORY_ACTION.NONE);
    expect(historyAction({...click, source: NAVIGATION_SOURCE.POP, redirected: true})).toBe(HISTORY_ACTION.REPLACE);
  });

  it('never writes a path the host owns', () => {
    expect(historyAction({...click, source: NAVIGATION_SOURCE.INITIAL, owned: false})).toBe(HISTORY_ACTION.NONE);
  });
});

describe('writeHistory', () => {
  it('skips a write to the path already shown', () => {
    const history = createMemoryHistory('/a');
    const push = vi.spyOn(history, 'push');
    writeHistory(history, '/a', HISTORY_ACTION.PUSH);
    expect(push).not.toHaveBeenCalled();
  });

  it('pushes and replaces', () => {
    const history = createMemoryHistory('/a');
    writeHistory(history, '/b', HISTORY_ACTION.PUSH);
    writeHistory(history, '/c', HISTORY_ACTION.REPLACE);
    expect(history.entries()).toEqual(['/a', '/c']);
  });
});

describe('createMemoryHistory', () => {
  it('moves back and forward and notifies listeners', () => {
    const history = createMemoryHistory('/a');
    const onPop = vi.fn();
    history.listen(onPop);
    history.push('/b');

    history.go(-1);
    expect(history.pathname()).toBe('/a');
    history.go(1);
    expect(history.pathname()).toBe('/b');
    expect(onPop.mock.calls).toEqual([['/a'], ['/b']]);
  });

  it('drops forward entries on a push', () => {
    const history = createMemoryHistory('/a');
    history.push('/b');
    history.go(-1);
    history.push('/c');
    expect(history.entries()).toEqual(['/a', '/c']);
  });
});
