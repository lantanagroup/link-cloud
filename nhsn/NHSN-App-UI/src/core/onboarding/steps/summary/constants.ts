import type {MrnSampleSource, PageRequest, ReportStatus} from '../../../api/contracts';
import type {TaskStatus} from '../../../fields';
import {TASK_KEY, TASK_STATUS} from '../../../shared/appConstants';
import type {HelpTab} from '../../../shared/types';
import type {TaskId} from '../../taskSteps';

export const SUMMARY_TASKS = [
  TASK_KEY.FACILITY,
  TASK_KEY.SERVER,
  TASK_KEY.HSLOC,
  TASK_KEY.ENCOUNTER,
  TASK_KEY.POI,
  TASK_KEY.IDENTITY,
  TASK_KEY.MRN,
  TASK_KEY.TEST
] as const satisfies readonly TaskId[];

export const SUMMARY_VALUE_TASKS: readonly TaskId[] = [
  TASK_KEY.FACILITY,
  TASK_KEY.SERVER,
  TASK_KEY.HSLOC,
  TASK_KEY.ENCOUNTER,
  TASK_KEY.POI,
  TASK_KEY.IDENTITY,
  TASK_KEY.MRN
];

export const REPORTS_SECTION = 'reports';

export const SECTION_OF_TASK: Partial<Record<TaskId, string>> = {
  [TASK_KEY.STATUS]: REPORTS_SECTION
};

export const RESULTS_STEP = 3;

export const SUMMARY_LIST_SEPARATOR = ', ';

export const SUMMARY_ICON_SIZE = 14;

export const REPORTS_PAGE: PageRequest = {page: 1, pageSize: 50};

export const SUMMARY_STATS: ReadonlyArray<{id: string; statuses: readonly TaskStatus[]; labelKey: string; className?: string}> = [
  {
    id: 'progress',
    statuses: [TASK_STATUS.PROGRESS, TASK_STATUS.ERRORS],
    labelKey: 'configSummary.stats.progress',
    className: 'nhsn-link__summary-stat--progress'
  },
  {
    id: 'attention',
    statuses: [TASK_STATUS.ATTENTION],
    labelKey: 'configSummary.stats.attention',
    className: 'nhsn-link__summary-stat--attention'
  },
  {id: 'none', statuses: [TASK_STATUS.NONE], labelKey: 'configSummary.stats.none'},
  {id: 'locked', statuses: [TASK_STATUS.LOCKED], labelKey: 'configSummary.stats.locked'}
];

export const MRN_SOURCE_KEY: Record<MrnSampleSource, string> = {
  Census: 'configSummary.fields.mrnSources.Census',
  Upload: 'configSummary.fields.mrnSources.Upload'
};

export const REPORT_STATUS_KEY: Record<ReportStatus, string> = {
  Pending: 'configSummary.reports.status.Pending',
  Complete: 'configSummary.reports.status.Complete',
  Failed: 'configSummary.reports.status.Failed',
  Cancelled: 'configSummary.reports.status.Cancelled'
};

export const REPORT_STATUS_CHIP: Record<ReportStatus, TaskStatus> = {
  Pending: TASK_STATUS.PROGRESS,
  Complete: TASK_STATUS.DONE,
  Failed: TASK_STATUS.ATTENTION,
  Cancelled: TASK_STATUS.LOCKED
};

export const SUMMARY_ROW_KEY = 'rowKey';

export const SUMMARY_SCROLL: ScrollIntoViewOptions = {block: 'start', behavior: 'smooth'};

export const REPORT_COLUMN = {
  REPORT: 'report',
  CREATED: 'created',
  MEASURES: 'measures',
  DATE_RANGE: 'dateRange',
  PATIENTS: 'patients',
  STATUS: 'status'
} as const;

export const REPORT_COLUMNS = Object.values(REPORT_COLUMN);

export const SUMMARY_COLUMN = {
  ID: 'id',
  CODE: 'code',
  SYSTEM: 'system',
  VALUE: 'value',
  ALIAS: 'alias',
  HSLOC: 'hsloc',
  STANDARD: 'standard',
  LIST: 'list',
  ELEMENT: 'element',
  RULE: 'rule'
} as const;

export const NO_CODE_SYSTEM = '';

export const WORKBOOK_HELP_TAB: HelpTab = 'worksheets';
