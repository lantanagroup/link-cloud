import type {ActionCompletedTaskKey, AutoSavedTaskKey, OnboardingTaskKey, TaskValuesByKey} from '../../api/contracts';
import {validateEncounter} from '../steps/encounter/validate';
import {validatePoi} from '../steps/poi/validate';
import {validateServer} from '../steps/server/validate';
import {validateFacility} from '../steps/facility-info/validate';
import {validateHsloc} from '../steps/hsloc/validate';
import type {TaskCheck} from './taskCheck';

export interface AutoSavedTaskDefinition<K extends AutoSavedTaskKey> {
  titleKey: string;
  /**
   * Pure client rules, mirroring the task's BFF handler. Empty values must give no `errors`.
   * Added with the task's screen (`steps/<screen>/validate.ts`); until then the BFF's own checks on save are the only ones.
   */
  validate?: (values: TaskValuesByKey[K]) => TaskCheck;
  /** Keep unsaved values in sessionStorage across a reload. False when the values can hold patient identifiers. */
  backup: boolean;
}

export interface ActionTaskDefinition {
  titleKey: string;
}

/**
 * One entry per task. Shared code looks a task up here rather than switching on its key, so a new
 * task is a new entry (TypeScript refuses a missing one) and no shared file changes.
 */
export const AUTO_SAVED_TASKS: {[K in AutoSavedTaskKey]: AutoSavedTaskDefinition<K>} = {
  Facility: {titleKey: 'onboarding:tasks.titles.Facility', validate: validateFacility, backup: true},
  Server: {titleKey: 'onboarding:tasks.titles.Server', validate: validateServer, backup: true},
  Hsloc: {titleKey: 'onboarding:tasks.titles.Hsloc', validate: validateHsloc, backup: true},
  Encounter: {titleKey: 'onboarding:tasks.titles.Encounter', validate: validateEncounter, backup: true},
  Poi: {titleKey: 'onboarding:tasks.titles.Poi', validate: validatePoi, backup: true},
  Identity: {titleKey: 'onboarding:tasks.titles.Identity', backup: true},
  // Rules and observations carry patient ids.
  Mrn: {titleKey: 'onboarding:tasks.titles.Mrn', backup: false}
};

export const ACTION_TASKS: Record<ActionCompletedTaskKey, ActionTaskDefinition> = {
  Test: {titleKey: 'onboarding:tasks.titles.Test'},
  Status: {titleKey: 'onboarding:tasks.titles.Status'}
};

/** Every task, for lists that don't care how a task completes (dashboard, sub-nav, re-check banners). */
export const TASKS: Record<OnboardingTaskKey, {titleKey: string}> = {
  ...AUTO_SAVED_TASKS,
  ...ACTION_TASKS
};
