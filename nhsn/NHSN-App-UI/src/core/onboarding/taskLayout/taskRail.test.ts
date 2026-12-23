import i18n from 'i18next';
import {beforeAll, describe, expect, it} from 'vitest';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {TASK_STATUS} from '../../shared/appConstants';
import type {TaskId, TaskProgress} from '../taskSteps';
import {taskRailGroups, taskRailProgress} from './taskRail';

const ALL: TaskId[] = ['facility', 'server', 'hsloc', 'encounter', 'poi', 'identity', 'mrn', 'test', 'status'];

function progressOf(completed: TaskId[], started: TaskId[] = [], attention: TaskId[] = []): TaskProgress {
  return {ehrSelected: true, completed: new Set(completed), started: new Set(started), attention: new Set(attention)};
}

let t: (key: string, options?: Record<string, unknown>) => string;

beforeAll(() => {
  i18n.addResourceBundle('en-US', 'onboarding', bundledOnboarding, true, true);
  t = i18n.getFixedT('en-US', 'onboarding');
});

describe('taskRailGroups', () => {
  it('lists every step with its count, and says why a step is locked', () => {
    const groups = taskRailGroups(progressOf(['facility']), new Map(), t);
    expect(groups.map(group => group.title)).toEqual([
      'Step 1 · Facility Details and Connections',
      'Step 2 · Mapping and Configuration',
      'Step 3 · Test and Validate'
    ]);
    expect(groups[0]).toMatchObject({number: 1, countLabel: '1/2', lockedReason: undefined});
    expect(groups[1].lockedReason).toBe('Opens when Step 1 is complete');
  });

  it('names each task and its state, with "Not started" for a task not begun', () => {
    const [step1] = taskRailGroups(progressOf(['facility']), new Map(), t);
    expect(step1.tasks).toEqual([
      {id: 'facility', label: 'Facility Details', status: TASK_STATUS.DONE, statusLabel: 'Complete'},
      {id: 'server', label: 'Set Up Server Connection', status: TASK_STATUS.NONE, statusLabel: 'Not started'}
    ]);
  });

  it('gives a locked task the reason it is locked', () => {
    const [step1] = taskRailGroups(progressOf([]), new Map(), t);
    expect(step1.tasks[1]).toMatchObject({status: TASK_STATUS.LOCKED, statusLabel: 'Opens when Facility Details is complete'});
  });

  it('says what changed for a task reset for re-check', () => {
    const groups = taskRailGroups(progressOf(['facility', 'server'], ['hsloc'], ['hsloc']), new Map([['hsloc', 'server']]), t);
    expect(groups[1].tasks[0]).toMatchObject({status: TASK_STATUS.ATTENTION, statusLabel: 'Re-check: Set Up Server Connection changed'});
  });
});

describe('taskRailProgress', () => {
  it('counts the tasks complete and each other state, leaving out states with none', () => {
    expect(taskRailProgress(progressOf(['facility']), t)).toEqual({
      title: 'Your progress',
      complete: 1,
      total: 9,
      label: 'tasks complete',
      legend: [
        {id: 'none', count: 1, label: 'not started'},
        {id: 'locked', count: 7, label: 'locked'}
      ]
    });
  });

  it('counts tasks in progress and needing attention first', () => {
    const {legend} = taskRailProgress(progressOf(['facility', 'server'], ['hsloc', 'encounter'], ['encounter']), t);
    expect(legend.map(item => `${item.count} ${item.label}`)).toEqual(['1 in progress', '1 need attention', '3 not started', '2 locked']);
  });

  it('says "All done" once every task is complete', () => {
    expect(taskRailProgress(progressOf(ALL), t).legend).toEqual([{id: 'allDone', label: 'All done'}]);
  });
});
