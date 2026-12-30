import {describe, expect, it} from 'vitest';
import {DASHBOARD_STEPS, TASK_IDS, isOpenStatus, isStartedStatus, isStepLocked, isTaskAvailable, isTaskId, nextTask, openTasksBeside, taskStatus} from './taskSteps';
import type {TaskId, TaskProgress} from './taskSteps';

const STEP_1_TASKS: TaskId[] = ['facility', 'server'];
const STEP_2_TASKS: TaskId[] = ['hsloc', 'encounter', 'poi', 'identity', 'mrn'];

function progress(completed: TaskId[] = [], started: TaskId[] = [], ehrSelected = true, attention: TaskId[] = []): TaskProgress {
  return {ehrSelected, completed: new Set(completed), started: new Set([...started, ...attention]), attention: new Set(attention)};
}

describe('isTaskId', () => {
  it('accepts the nine task ids only', () => {
    expect(TASK_IDS.every(isTaskId)).toBe(true);
    expect(isTaskId('Facility')).toBe(false);
    expect(isTaskId('')).toBe(false);
  });
});

describe('isTaskAvailable', () => {
  it('opens Facility Details only once an EHR is chosen', () => {
    expect(isTaskAvailable('facility', progress([], [], false))).toBe(false);
    expect(isTaskAvailable('facility', progress())).toBe(true);
  });

  it('opens Server Connection after Facility Details', () => {
    expect(isTaskAvailable('server', progress())).toBe(false);
    expect(isTaskAvailable('server', progress(['facility']))).toBe(true);
  });

  it.each(STEP_2_TASKS)('opens %s only after all of step 1', task => {
    expect(isTaskAvailable(task, progress(['facility']))).toBe(false);
    expect(isTaskAvailable(task, progress(STEP_1_TASKS))).toBe(true);
  });

  it('opens Test FHIR Reports after every step 2 task, then Report Status after it', () => {
    const almost = [...STEP_1_TASKS, ...STEP_2_TASKS.slice(1)];
    expect(isTaskAvailable('test', progress(almost))).toBe(false);
    expect(isTaskAvailable('test', progress([...STEP_1_TASKS, ...STEP_2_TASKS]))).toBe(true);
    expect(isTaskAvailable('status', progress([...STEP_1_TASKS, ...STEP_2_TASKS]))).toBe(false);
    expect(isTaskAvailable('status', progress([...STEP_1_TASKS, ...STEP_2_TASKS, 'test']))).toBe(true);
  });
});

describe('taskStatus', () => {
  it('reports complete before checking availability', () => {
    expect(taskStatus('server', progress(['server']))).toBe('done');
  });

  it('reports na, ready and in progress', () => {
    expect(taskStatus('server', progress())).toBe('locked');
    expect(taskStatus('facility', progress())).toBe('none');
    expect(taskStatus('facility', progress([], ['facility']))).toBe('progress');
  });

  it('keeps a started task na while it is not available', () => {
    expect(taskStatus('server', progress([], ['server']))).toBe('locked');
  });

  it('reports a started task the BFF flags as needing attention', () => {
    expect(taskStatus('server', progress(['facility'], [], true, ['server']))).toBe('attention');
  });

  it('keeps a flagged task na while it is not available', () => {
    expect(taskStatus('server', progress([], [], true, ['server']))).toBe('locked');
  });
});

describe('isOpenStatus', () => {
  it('opens ready, in-progress, errors-to-fix and needs-attention tasks only', () => {
    expect(isOpenStatus('none')).toBe(true);
    expect(isOpenStatus('progress')).toBe(true);
    expect(isOpenStatus('errors')).toBe(true);
    expect(isOpenStatus('attention')).toBe(true);
    expect(isOpenStatus('locked')).toBe(false);
    expect(isOpenStatus('done')).toBe(false);
    expect(isOpenStatus(undefined)).toBe(false);
  });
});

describe('isStartedStatus', () => {
  it('counts in-progress, errors-to-fix and needs-attention tasks as started', () => {
    expect(isStartedStatus('progress')).toBe(true);
    expect(isStartedStatus('errors')).toBe(true);
    expect(isStartedStatus('attention')).toBe(true);
    expect(isStartedStatus('none')).toBe(false);
    expect(isStartedStatus('done')).toBe(false);
    expect(isStartedStatus('locked')).toBe(false);
  });
});

describe('nextTask', () => {
  it('is nothing before an EHR is chosen', () => {
    expect(nextTask(progress([], [], false))).toBeUndefined();
  });

  it('is the first ready or in-progress task in step order', () => {
    expect(nextTask(progress())).toBe('facility');
    expect(nextTask(progress(['facility'], ['server']))).toBe('server');
    expect(nextTask(progress(STEP_1_TASKS))).toBe('hsloc');
  });

  it('sends the user to a task that needs attention', () => {
    expect(nextTask(progress(['facility'], [], true, ['server']))).toBe('server');
  });

  it('resumes a started task before an earlier ready one, and a flagged task before both', () => {
    expect(nextTask(progress(STEP_1_TASKS, ['mrn']))).toBe('mrn');
    expect(nextTask(progress(STEP_1_TASKS, ['hsloc'], true, ['identity']))).toBe('identity');
  });

  it('is nothing once every task is complete', () => {
    expect(nextTask(progress([...TASK_IDS]))).toBeUndefined();
  });
});

describe('openTasksBeside', () => {
  it('lists the unfinished open tasks in step order, without the current one', () => {
    expect(openTasksBeside('facility', true, progress([...STEP_1_TASKS, 'hsloc'], ['encounter']))).toEqual(['encounter', 'poi', 'identity', 'mrn']);
    expect(openTasksBeside('poi', false, progress([...STEP_1_TASKS, 'encounter']))).toEqual(['hsloc', 'identity', 'mrn']);
  });

  it('opens what finishing the current task unlocks', () => {
    expect(openTasksBeside('facility', true, progress())).toEqual(['server']);
    expect(openTasksBeside('server', true, progress(['facility']))).toEqual(STEP_2_TASKS);
    expect(openTasksBeside('mrn', true, progress([...STEP_1_TASKS, 'hsloc', 'encounter', 'poi', 'identity']))).toEqual(['test']);
  });

  it('keeps locked what an unfinished current task blocks, even if it was saved as complete', () => {
    expect(openTasksBeside('server', false, progress(STEP_1_TASKS))).toEqual([]);
    expect(openTasksBeside('mrn', false, progress([...STEP_1_TASKS, ...STEP_2_TASKS]))).toEqual([]);
  });
});

describe('isStepLocked', () => {
  const [step1, step2, step3] = DASHBOARD_STEPS;

  it('locks a step while none of its tasks is available', () => {
    expect(isStepLocked(step1, progress([], [], false))).toBe(true);
    expect(isStepLocked(step2, progress(['facility']))).toBe(true);
    expect(isStepLocked(step3, progress(STEP_1_TASKS))).toBe(true);
  });

  it('unlocks a step once any task in it is available', () => {
    expect(isStepLocked(step1, progress())).toBe(false);
    expect(isStepLocked(step2, progress(STEP_1_TASKS))).toBe(false);
  });
});
