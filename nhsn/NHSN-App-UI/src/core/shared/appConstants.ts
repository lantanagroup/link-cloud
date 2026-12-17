import {
  LuCircleAlert,
  LuCircleCheck,
  LuCirclePause,
  LuCircleX,
  LuFileSpreadsheet,
  LuInfo,
  LuLoaderCircle,
  LuRefreshCw,
  LuSave,
  LuTriangleAlert,
  LuUsers
} from 'react-icons/lu';
import type {IconType} from 'react-icons';
import type {BadgeTone} from '../fields/Badge';
import type {AutoSavedTaskKey, OnboardingTaskKey, ReportingFrequency} from '../api/contracts';
import type {ButtonSize, ButtonVariant, IconButtonVariant, StatusIconStatus, TaskStatus} from '../fields/Button';
import type {LinkVariant} from '../fields/Link';
import type {ModalSize} from '../fields/Modal';
import type {PillVariant} from '../fields/Pill';
import type {SupportKind} from '../fields/SupportIcon';
import type {TimelineNodeState} from '../fields/TimelineNode';
import type {ToastTone} from '../fields/Toast';
import type {NotificationVariant} from '../notifications/NotificationProvider';
import type {UploadResult} from '../fields/UploadCard';

export const GUIDANCE: ReadonlyArray<{key: string; icon: IconType}> = [
  {key: 'saved', icon: LuSave},
  {key: 'revisit', icon: LuRefreshCw},
  {key: 'experts', icon: LuUsers},
  {key: 'worksheets', icon: LuFileSpreadsheet}
];

export const FAQ_IDS: readonly number[] = [1, 2, 3, 4, 5];

export const HSLOC_REFERENCE = [
  {code: '1060-3', name: 'Medical Ward', label: 'IN:ACUTE:WARD:M'},
  {code: '1027-2', name: 'Medical Critical Care', label: 'IN:ACUTE:CC:M'},
  {code: '1030-6', name: 'Surgical Critical Care', label: 'IN:ACUTE:CC:S'},
  {code: '1108-0', name: 'Emergency Department', label: 'OUT:ACUTE:ED'},
  {code: '1072-8', name: 'Surgical Ward', label: 'IN:ACUTE:WARD:S'},
  {code: '1034-8', name: 'Labor and Delivery Ward', label: 'IN:ACUTE:WARD:LD'},
  {code: '1045-4', name: 'Pediatric Medical Ward', label: 'IN:ACUTE:WARD:M_PED'},
  {code: '1039-7', name: 'Neonatal Critical Care (Level III)', label: 'IN:ACUTE:CC:NICU3'}
] as const;

export const HELP_TABLE_PAGE_SIZES = [10, 20, 50];

export type WorksheetId = 'server' | 'mapping' | 'poi' | 'instructions';
export const WORKSHEETS: readonly WorksheetId[] = ['server', 'mapping', 'poi', 'instructions'];

export const EXPERTS: readonly SupportKind[] = ['it', 'mapping', 'clinical'];

export type AlertTone = 'success' | 'warning' | 'danger' | 'info' | 'pause';

export const ALERT_TONE_ICON: Record<AlertTone, IconType> = {
  success: LuCircleCheck,
  warning: LuTriangleAlert,
  danger: LuCircleX,
  info: LuInfo,
  pause: LuCirclePause
};

export const ALERT_TONE_TYPE: Record<AlertTone, 'info' | 'warning' | 'error' | 'success'> = {
  success: 'success',
  warning: 'warning',
  danger: 'error',
  info: 'info',
  pause: 'info'
};

export const ALERT_TONE_CLASS: Record<AlertTone, string> = {
  success: 'nhsn-link__ds-alert--success',
  warning: 'nhsn-link__ds-alert--warning',
  danger: 'nhsn-link__ds-alert--danger',
  info: 'nhsn-link__ds-alert--info',
  pause: 'nhsn-link__ds-alert--pause'
};

export type BadgeCoreVariant = 'primary' | 'success' | 'warning' | 'error' | 'info' | 'base';

export type TaskKey = 'facility' | 'server' | 'hsloc' | 'encounter' | 'poi' | 'identity' | 'mrn' | 'test' | 'status';

export const BADGE_TONE_VARIANT: Record<BadgeTone, BadgeCoreVariant> = {
  info: 'info',
  success: 'success',
  danger: 'error',
  lock: 'base',
  neutral: 'base',
  flagged: 'warning'
};

export const BADGE_TONE_CLASS: Record<BadgeTone, string> = {
  info: 'nhsn-link__ds-badge--info',
  success: 'nhsn-link__ds-badge--success',
  danger: 'nhsn-link__ds-badge--danger',
  lock: 'nhsn-link__ds-badge--lock',
  neutral: 'nhsn-link__ds-badge--neutral',
  flagged: 'nhsn-link__ds-badge--flagged'
};

export const BUTTON_VARIANT_CLASS: Record<ButtonVariant, string> = {
  primary: 'nhsn-link__ds-button--primary',
  outline: 'nhsn-link__ds-button--outline',
  subtle: 'nhsn-link__ds-button--subtle',
  tertiary: 'nhsn-link__ds-button--tertiary',
  danger: 'nhsn-link__ds-button--danger'
};

export const BUTTON_SIZE_CLASS: Record<ButtonSize, string> = {
  lg: 'nhsn-link__ds-button--lg',
  md: 'nhsn-link__ds-button--md',
  sm: 'nhsn-link__ds-button--sm'
};

export const ICON_BUTTON_VARIANT_CLASS: Record<IconButtonVariant, string> = {
  outline: 'nhsn-link__ds-icon-button--outline',
  ghost: 'nhsn-link__ds-icon-button--ghost',
  danger: 'nhsn-link__ds-icon-button--danger'
};

export const LINK_VARIANT_CLASS: Record<LinkVariant, string> = {
  inline: 'nhsn-link__ds-link--inline',
  chip: 'nhsn-link__ds-link--chip',
  'chip-lg': 'nhsn-link__ds-link--chip-lg'
};

export const LINK_ICON_SIZE: Record<LinkVariant, number> = {inline: 18, chip: 24, 'chip-lg': 28};

export const MODAL_SIZE_CLASS: Record<ModalSize, string> = {
  sm: 'nhsn-link__ds-modal-panel--sm',
  md: 'nhsn-link__ds-modal-panel--md',
  lg: 'nhsn-link__ds-modal-panel--lg'
};

export const PILL_VARIANT_CLASS: Record<PillVariant, string> = {
  chip: 'nhsn-link__ds-pill--chip',
  range: 'nhsn-link__ds-pill--range',
  tag: 'nhsn-link__ds-pill--tag'
};

export const STATUS_ICON_CLASS: Record<StatusIconStatus, string> = {
  na: 'nhsn-link__ds-status--na',
  ready: 'nhsn-link__ds-status--ready',
  progress: 'nhsn-link__ds-status--progress',
  attention: 'nhsn-link__ds-status--attention',
  complete: 'nhsn-link__ds-status--complete',
  success: 'nhsn-link__ds-status--success',
  failed: 'nhsn-link__ds-status--failed',
  loading: 'nhsn-link__ds-status--loading'
};

export const TIMELINE_NODE_STATE_CLASS: Record<TimelineNodeState, string> = {
  done: 'nhsn-link__ds-timeline-node--done',
  current: 'nhsn-link__ds-timeline-node--current',
  fail: 'nhsn-link__ds-timeline-node--fail',
  warn: 'nhsn-link__ds-timeline-node--warn',
  idle: 'nhsn-link__ds-timeline-node--idle'
};

export const TOAST_TONE_ICON: Record<ToastTone, IconType> = {
  default: LuCircleCheck,
  danger: LuCircleAlert,
  info: LuInfo,
  saving: LuLoaderCircle
};

export const UPLOAD_RESULT_TONE: Record<UploadResult, AlertTone> = {
  success: 'success',
  partial: 'warning',
  failure: 'danger'
};

export const HELP_LANGUAGES = ['en', 'es'];

export const HELP_TAB_VIEWS = ['faq', 'hsloc', 'encounter', 'worksheets'] as const;

export const HELP_STEP_TASKS: Record<number, TaskKey[]> = {
  1: ['facility', 'server'],
  2: ['hsloc', 'encounter', 'poi', 'identity', 'mrn'],
  3: ['test', 'status']
};

export const HELP_TASK_EXPERTS: Partial<Record<TaskKey, Array<'it' | 'mapping'>>> = {
  server: ['it'],
  hsloc: ['it', 'mapping'],
  encounter: ['it', 'mapping'],
  poi: ['it'],
  identity: ['it'],
  mrn: ['it', 'mapping']
};

export const HELP_RESOURCE_TASKS: TaskKey[] = ['server', 'hsloc', 'encounter', 'poi', 'identity', 'test'];

export const WELCOME_EXPECT_TOPICS = ['steps', 'visits'] as const;

export const WELCOME_TEAM_TOPICS = ['worksheets', 'experts', 'faq'] as const;

export const WELCOME_EXPERT_KINDS: SupportKind[] = ['mapping', 'it', 'clinical'];

export const STEP_ID = {
  WELCOME: 'welcome',
  DASHBOARD: 'dashboard',
  FACILITY_INFO: 'facility-info',
  FHIR: 'fhir',
  HSLOC: 'hsloc',
  ENCOUNTER: 'encounter'
} as const;

export const QUERY_KEYS = {
  VENDOR_PROFILES: 'vendorProfiles',
  TIMEZONES: 'timezones',
  REPORTING_PLAN: 'reportingPlan',
  ENCOUNTER_CODES_PAGE: 'encounterCodesPage',
  HSLOC_CODES: 'hslocCodes',
  HSLOC_MAPPINGS: 'hslocMappings',
  HSLOC_CODES_PAGE: 'hslocCodesPage',
  ONBOARDING_TASKS: 'onboardingTasks',
  ONBOARDING_TASK: 'onboardingTask',
  REPORT_ACKNOWLEDGEMENT: 'reportAcknowledgement',
  USER_INFO: 'userInfo'
} as const;

export const ONBOARDING_TASKS_QUERY_KEY = [QUERY_KEYS.ONBOARDING_TASKS] as const;

export function onboardingTaskQueryKey(task: AutoSavedTaskKey) {
  return [QUERY_KEYS.ONBOARDING_TASK, task] as const;
}

export const VENDOR_RESET_TASKS: readonly OnboardingTaskKey[] = ['Poi', 'Mrn', 'Test', 'Status'];

export const VENDOR_CHANGE_QUERY_KEYS: readonly (readonly string[])[] = [
  ...VENDOR_RESET_TASKS.map(task => [QUERY_KEYS.ONBOARDING_TASK, task]),
  [QUERY_KEYS.REPORT_ACKNOWLEDGEMENT]
];

export const DASHBOARD_TAB = 'dashboard';

export const FHIR_PACKET_FILE = 'NHSN-dQM-Onboarding-Packet.zip';
export const FHIR_ERRORS_FILE = 'NHSN-Server-Connection-Errors.txt';
export const FHIR_SPEC_URL = 'https://www.hl7.org/fhir/R4/index.html';

export const WORKSHEET_IMPORT_ACCEPT = '.xlsx,.xls';

export const DASHBOARD_LEGEND_STATUSES: readonly TaskStatus[] = ['na', 'ready', 'progress', 'attention', 'complete'];
export const DASHBOARD_LEGEND_SUPPORT: readonly SupportKind[] = ['it', 'mapping', 'clinical'];

export const HELP_TICKET_TASKS: readonly string[] = [
  'general',
  'facility',
  'server',
  'hsloc',
  'encounter',
  'poi',
  'identity',
  'mrn',
  'test',
  'status'
];
export const HELP_TICKET_CATEGORIES: readonly string[] = ['technical', 'question', 'plan', 'accuracy', 'other'];
export const HELP_TICKET_DEFAULT_TASK = 'general';
export const HELP_TICKET_DEFAULT_CATEGORY = 'technical';

export const MEASURE_TYPE_KEY: Partial<Record<ReportingFrequency, string>> = {
  Daily: 'onboarding:facility.dmrp.types.daily',
  Monthly: 'onboarding:facility.dmrp.types.monthly'
};

export const MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'] as const;

export const PREVIEW_MEASURE_NAME = {
  ADULT_SEPSIS: 'Adult Sepsis Bacteria & Fungemia',
  GLYCEMIC_CONTROL: 'Glycemic Control'
} as const;

export const ONBOARDING_STEP_NUMBERS = [1, 2, 3] as const;

export const HELP_STEPS: number[] = [...ONBOARDING_STEP_NUMBERS];

export const EXIT_CONTROL = {
  PREVIOUS: 'previous',
  NEXT: 'next',
  SAVE_EXIT: 'saveExit',
  DASHBOARD: 'dashboard',
  FACILITY: 'facility'
} as const;
export type ExitControl = (typeof EXIT_CONTROL)[keyof typeof EXIT_CONTROL];

export const FHIR_EXIT_DESTINATION = {
  [EXIT_CONTROL.PREVIOUS]: STEP_ID.FACILITY_INFO,
  [EXIT_CONTROL.FACILITY]: STEP_ID.FACILITY_INFO,
  [EXIT_CONTROL.NEXT]: STEP_ID.DASHBOARD,
  [EXIT_CONTROL.DASHBOARD]: STEP_ID.DASHBOARD
} as const;

export const CONNECTION_OUTCOME = {
  TESTING: 'testing',
  SUCCESS: 'success',
  FAILED: 'failed'
} as const;

export const I18N_NS_ONBOARDING = 'onboarding';

export const HELP_TOPIC = {
  FAQ: 'faq',
  HSLOC: 'hsloc',
  ENCOUNTER: 'encounter',
  WORKSHEETS: 'worksheets',
  EXPERTS: 'experts'
} as const;

export const TASK_KEY = {
  FACILITY: 'facility',
  SERVER: 'server',
  HSLOC: 'hsloc',
  ENCOUNTER: 'encounter',
  POI: 'poi',
  IDENTITY: 'identity',
  MRN: 'mrn',
  TEST: 'test',
  STATUS: 'status'
} as const;

export const SUPPORT_KIND = {
  IT: 'it',
  MAPPING: 'mapping',
  CLINICAL: 'clinical'
} as const;

export const BUTTON_SIZE = {LG: 'lg', MD: 'md', SM: 'sm'} as const;
export const BUTTON_VARIANT = {PRIMARY: 'primary', OUTLINE: 'outline', SUBTLE: 'subtle', TERTIARY: 'tertiary', DANGER: 'danger'} as const;

export const FHIR_FIELD = {URL: 'url', MIN_PULL: 'minPull', MAX_PULL: 'maxPull'} as const;

export const TABLE_SCOPE_COL = 'col';

export const MOCK_APPLIED_TASKS = [
  TASK_KEY.SERVER,
  TASK_KEY.HSLOC,
  TASK_KEY.ENCOUNTER,
  TASK_KEY.POI,
  TASK_KEY.IDENTITY
] as const;

export const NOTIFICATION_VARIANT_TONE: Record<NotificationVariant, ToastTone> = {
  success: 'default',
  error: 'danger',
  info: 'info'
};

/** The dashboard step (a number under `dashboard.steps`) that each task screen belongs to. */
export const STEP_TAB = {
  FACILITY_SERVER: 1,
  MAPPING: 2
} as const;
