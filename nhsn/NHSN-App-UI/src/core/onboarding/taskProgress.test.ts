import {describe, expect, it} from 'vitest';
import type {OnboardingTaskState} from '../api/contracts';
import {STEP_ID} from '../shared/appConstants';
import {attentionTasks, completedTasks, recheckReasons, startedTasks, taskProgressOf, taskStatusFor, taskStepId} from './taskProgress';

const STATES: OnboardingTaskState[] = [
  {key: 'Facility', status: 'Complete'},
  {key: 'Server', status: 'InProgress'},
  {key: 'Hsloc', status: 'Recheck', recheckReason: 'Facility'},
  {key: 'Encounter', status: 'Ready'},
  {key: 'Poi', status: 'NotAvailable'},
  {key: 'Identity', status: 'NeedsAttention'}
];

describe('recheckReasons', () => {
  it('maps each task reset for re-check to the task that changed', () => {
    expect([...recheckReasons(STATES)]).toEqual([['hsloc', 'facility']]);
  });

  it('is empty while the task rows load', () => {
    expect(recheckReasons(undefined).size).toBe(0);
  });
});

describe('taskStatusFor', () => {
  it("is the Dashboard's status for the task", () => {
    expect(taskStatusFor(STATES, true, 'facility')).toBe('done');
    expect(taskStatusFor(STATES, true, 'server')).toBe('progress');
    expect(taskStatusFor(STATES, true, 'hsloc')).toBe('locked');
  });

  it('shows a re-check or a failed check as needing attention once the task is available', () => {
    const states: OnboardingTaskState[] = [
      {key: 'Facility', status: 'Complete'},
      {key: 'Server', status: 'NeedsAttention'}
    ];
    expect(taskStatusFor(states, true, 'server')).toBe('attention');
    expect(taskStatusFor([{key: 'Facility', status: 'Recheck', recheckReason: 'Server'}], true, 'facility')).toBe('attention');
  });

  it('locks a task by the Dashboard rules even when its row says Ready', () => {
    const allReady: OnboardingTaskState[] = [{key: 'Server', status: 'Ready'}];
    expect(taskStatusFor(allReady, true, 'server')).toBe('locked');
    expect(taskStatusFor(allReady, false, 'facility')).toBe('locked');
  });

  it('is unknown while the task rows load', () => {
    expect(taskStatusFor(undefined, true, 'server')).toBeUndefined();
  });
});

describe('taskProgressOf', () => {
  it('carries the EHR choice with the completed, started and needs-attention tasks', () => {
    const progress = taskProgressOf(STATES, true);
    expect(progress.ehrSelected).toBe(true);
    expect([...progress.completed]).toEqual(['facility']);
    expect([...progress.started]).toEqual(['server', 'hsloc', 'identity']);
    expect([...progress.attention]).toEqual(['hsloc', 'identity']);
  });
});

describe('completedTasks', () => {
  it('is empty while the statuses load', () => {
    expect([...completedTasks(undefined)]).toEqual([]);
  });

  it('lists the tasks the BFF reports Complete', () => {
    expect([...completedTasks(STATES)]).toEqual(['facility']);
  });
});

describe('startedTasks', () => {
  it('counts in-progress tasks, tasks reset for re-check and tasks needing attention', () => {
    expect([...startedTasks(STATES)]).toEqual(['server', 'hsloc', 'identity']);
  });
});

describe('attentionTasks', () => {
  it('lists the tasks reset for re-check or with a failed or out-of-date check', () => {
    expect([...attentionTasks(STATES)]).toEqual(['hsloc', 'identity']);
  });
});

describe('taskStepId', () => {
  it('maps the built task screens to their steps', () => {
    expect(taskStepId('facility')).toBe(STEP_ID.FACILITY_INFO);
    expect(taskStepId('server')).toBe(STEP_ID.FHIR);
  });

  it('has a step for the hsloc task', () => {
    expect(taskStepId('hsloc')).toBe('hsloc');
  });

  it('has a step for the encounter mapping task', () => {
    expect(taskStepId('encounter')).toBe('encounter');
  });

  it('has no step for a task that is not built', () => {
    expect(taskStepId('poi')).toBeUndefined();
  });
});
