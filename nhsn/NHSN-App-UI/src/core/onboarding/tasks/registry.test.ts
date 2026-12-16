import {describe, expect, it} from 'vitest';
import type {AutoSavedTaskKey, OnboardingTaskKey} from '../../api/contracts';
import bundledOnboarding from '../../localization/bundled/onboarding.json';
import {ACTION_TASKS, AUTO_SAVED_TASKS, TASKS} from './registry';
import {hasFormatErrors, REQUIRED_CODE, TASK_ERROR} from './taskCheck';

// Typed as a Record so adding a key to OnboardingTaskKey fails to compile until it is listed here.
const EVERY_TASK: Record<OnboardingTaskKey, true> = {
  Facility: true,
  Server: true,
  Hsloc: true,
  Encounter: true,
  Poi: true,
  Identity: true,
  Mrn: true,
  Test: true,
  Status: true
};

function translation(key: string): unknown {
  const path = key.replace(/^onboarding:/, '').split('.');
  return path.reduce<unknown>(
    (node, part) => (typeof node === 'object' && node !== null ? (node as Record<string, unknown>)[part] : undefined),
    bundledOnboarding
  );
}

const autoSavedKeys = Object.keys(AUTO_SAVED_TASKS) as AutoSavedTaskKey[];

describe('task registry', () => {
  it('defines every task exactly once', () => {
    expect(Object.keys(TASKS).sort()).toEqual(Object.keys(EVERY_TASK).sort());
    expect([...autoSavedKeys, ...Object.keys(ACTION_TASKS)].sort()).toEqual(Object.keys(EVERY_TASK).sort());
  });

  it.each(Object.keys(EVERY_TASK) as OnboardingTaskKey[])('has a bundled title for %s', task => {
    expect(typeof translation(TASKS[task].titleKey)).toBe('string');
  });

  it.each(autoSavedKeys)('lets %s save empty values as a draft that is not complete', task => {
    // An empty form must never be a format error, or a fresh task could not be saved at all.
    // A task gets its rules with its screen; until then it has none to check.
    const validate = AUTO_SAVED_TASKS[task].validate;
    if (!validate) {
      return;
    }
    const check = validate({});
    expect(hasFormatErrors(check)).toBe(false);
    expect(check.missing.length).toBeGreaterThan(0);
  });

  it.each([...Object.values(TASK_ERROR), REQUIRED_CODE])('has bundled copy for error code %s', code => {
    expect(typeof translation(`onboarding:tasks.errors.${code}`)).toBe('string');
  });
});
