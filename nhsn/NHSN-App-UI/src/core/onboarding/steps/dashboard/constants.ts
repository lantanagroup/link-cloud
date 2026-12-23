import type {TaskStatus} from '../../../fields';
import {SUPPORT_KIND, TASK_STATUS, type SupportKind} from '../../../shared/appConstants';
import {HELP_TEXT} from '../../../help/constants';
import type {TaskId} from '../../taskSteps';
import type {LearnContent, LearnTopic} from './types';

export const TASK_SUPPORT: Record<TaskId, SupportKind[]> = {
  facility: [],
  server: [SUPPORT_KIND.IT],
  hsloc: [SUPPORT_KIND.MAPPING],
  encounter: [SUPPORT_KIND.MAPPING],
  poi: [SUPPORT_KIND.IT],
  identity: [SUPPORT_KIND.IT],
  mrn: [SUPPORT_KIND.IT, SUPPORT_KIND.MAPPING],
  test: [SUPPORT_KIND.CLINICAL],
  status: [SUPPORT_KIND.CLINICAL]
};

/** Each task state's label, as the status legend and every task link name it. */
export const STATUS_LABEL_KEY: Record<TaskStatus, string> = {
  [TASK_STATUS.LOCKED]: 'onboarding:dashboard.status.locked',
  [TASK_STATUS.NONE]: 'onboarding:dashboard.status.ready',
  [TASK_STATUS.PROGRESS]: 'onboarding:dashboard.status.progress',
  [TASK_STATUS.ERRORS]: 'onboarding:dashboard.status.errors',
  [TASK_STATUS.ATTENTION]: 'onboarding:dashboard.status.attention',
  [TASK_STATUS.DONE]: 'onboarding:dashboard.status.complete'
};

/** The status legend's order, from the design. */
export const LEGEND_STATUSES: readonly TaskStatus[] = [
  TASK_STATUS.NONE,
  TASK_STATUS.PROGRESS,
  TASK_STATUS.ERRORS,
  TASK_STATUS.ATTENTION,
  TASK_STATUS.DONE,
  TASK_STATUS.LOCKED
];

/** The progress bar's segment for each state; a task not yet started keeps the plain track. */
export const PROGRESS_SEGMENT_CLASS: Record<TaskStatus, string> = {
  [TASK_STATUS.LOCKED]: 'nhsn-link__dashboard-segment',
  [TASK_STATUS.NONE]: 'nhsn-link__dashboard-segment',
  [TASK_STATUS.PROGRESS]: 'nhsn-link__dashboard-segment nhsn-link__dashboard-segment--progress',
  [TASK_STATUS.ERRORS]: 'nhsn-link__dashboard-segment nhsn-link__dashboard-segment--attention',
  [TASK_STATUS.ATTENTION]: 'nhsn-link__dashboard-segment nhsn-link__dashboard-segment--attention',
  [TASK_STATUS.DONE]: 'nhsn-link__dashboard-segment nhsn-link__dashboard-segment--done'
};

/** The topics an ⓘ button explains in a short dialog before the Help panel. */
export const LEARN_TOPIC = {EXPERTS: 'experts', WORKSHEETS: 'worksheets'} as const;

/** Each topic's dialog. The experts dialog reads the Help panel's Your experts copy, so the two never drift. */
export const LEARN_CONTENT: Record<LearnTopic, LearnContent> = {
  [LEARN_TOPIC.EXPERTS]: {
    title: HELP_TEXT.expertsTitle,
    before: [HELP_TEXT.expertsIntro],
    experts: true,
    after: [HELP_TEXT.expertsOutro]
  },
  [LEARN_TOPIC.WORKSHEETS]: {
    title: 'onboarding:dashboard.learnMore.worksheets',
    before: ['onboarding:dashboard.learn.worksheets.workbook', 'onboarding:dashboard.learn.worksheets.share', 'onboarding:dashboard.learn.worksheets.review'],
    experts: false,
    after: []
  }
};

/** An expert's glyph in the legend. */
export const LEGEND_EXPERT_ICON_SIZE = 14;

/** A task-state mark in the legend, smaller than in the cards as the design draws it. */
export const LEGEND_STATUS_ICON_SIZE = 15;

/** Epic's census lists, one FHIR List id each (the BFF's CensusListKeys). */
export const CENSUS_LIST_COUNT = 6;

/** The Patient of Interest List and the Organization Identification answers the summaries read. */
export const CENSUS_REVIEW_VALID = 'Valid';
export const IDENTITY_METHOD_MANAGING_ORG = 'managing-org';

/** An IANA zone id joins its words with underscores; the design shows them as spaces (America/New York). */
export const TIME_ZONE_WORD_SEPARATOR = /_/g;
