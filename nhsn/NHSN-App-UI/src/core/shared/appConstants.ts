import {LuFileText, LuList, LuRefreshCw, LuUser} from 'react-icons/lu';
import type {IconType} from 'react-icons';
import type {AutoSavedTaskKey, OnboardingStatus, OnboardingTaskKey, ReportingFrequency, TaskDisplayStatus} from '../api/contracts';
import type {IconName} from '../fields/icons';
import type {NotificationVariant} from '../notifications/NotificationProvider';

export const GUIDANCE: ReadonlyArray<{key: string; icon: IconType}> = [
  {key: 'saved', icon: LuFileText},
  {key: 'revisit', icon: LuRefreshCw},
  {key: 'experts', icon: LuUser},
  {key: 'worksheets', icon: LuList}
];

export const FAQ_IDS: readonly number[] = [1, 2, 3, 4, 5, 6, 7, 8];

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

export const EXPERTS: readonly SupportKind[] = ['it', 'mapping', 'clinical'];

export type SupportKind = 'it' | 'mapping' | 'clinical';

export type TaskKey = 'facility' | 'server' | 'hsloc' | 'encounter' | 'poi' | 'identity' | 'mrn' | 'test' | 'status';

/** The Help drawer's tabs, in order; each is also its label's key under `help.tabs`. */
export const HELP_TABS = ['faqs', 'worksheets', 'experts'] as const;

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

/** The glyph for each recommended expert. */
export const EXPERT_ICON: Record<SupportKind, IconName> = {
  mapping: 'expertMapping',
  it: 'expertItEhr',
  clinical: 'expertQuality'
};

export const STEP_ID = {
  WELCOME: 'welcome',
  DASHBOARD: 'dashboard',
  FACILITY_INFO: 'facility-info',
  FHIR: 'fhir',
  HSLOC: 'hsloc',
  ENCOUNTER: 'encounter',
  SUMMARY: 'summary'
} as const;

export const QUERY_KEYS = {
  VENDOR_PROFILES: 'vendorProfiles',
  TIMEZONES: 'timezones',
  REPORTING_PLAN: 'reportingPlan',
  ENCOUNTER_CODES_PAGE: 'encounterCodesPage',
  HSLOC_CODES: 'hslocCodes',
  HSLOC_MAPPINGS: 'hslocMappings',
  HSLOC_CODES_PAGE: 'hslocCodesPage',
  CENSUS_PATIENTS: 'censusPatients',
  ONBOARDING_TASKS: 'onboardingTasks',
  ONBOARDING_TASK: 'onboardingTask',
  ONBOARDING_TASK_DETAILS: 'onboardingTaskDetails',
  REPORT_ACKNOWLEDGEMENT: 'reportAcknowledgement',
  REPORTS: 'reports',
  USER_INFO: 'userInfo'
} as const;

export const ONBOARDING_TASKS_QUERY_KEY = [QUERY_KEYS.ONBOARDING_TASKS] as const;
export const ONBOARDING_TASK_DETAILS_QUERY_KEY = [QUERY_KEYS.ONBOARDING_TASK_DETAILS] as const;

export function onboardingTaskQueryKey(task: AutoSavedTaskKey) {
  return [QUERY_KEYS.ONBOARDING_TASK, task] as const;
}

export const TASK_ACTION_ROUTE = {SERVER_TEST_CONNECTION: '/onboarding/tasks/server/test-connection'} as const;

export const TASK_DETAILS_ROUTE = '/onboarding/tasks/details';

export const PATIENTS_OF_INTEREST_ROUTE = '/patients-of-interest';

export const IF_MATCH_HEADER = 'If-Match';

/** Remount key before the first save, when there is no RowVersion. */
export const UNSAVED_TASK_KEY = 'new';

export const SHOW_ISSUE_SCROLL: ScrollIntoViewOptions = {block: 'center', behavior: 'smooth'};

/** Kendo marks some controls only with `.k-invalid` on a wrapper. */
export const INVALID_FIELD_SELECTOR = '.k-invalid, [aria-invalid="true"]:not(.k-invalid *)';
export const TASK_SUMMARY_SELECTOR = '[data-task-summary]';

export const ONBOARDING_TASK_KEYS: readonly OnboardingTaskKey[] = [
  'Facility',
  'Server',
  'Hsloc',
  'Encounter',
  'Poi',
  'Identity',
  'Mrn',
  'Test',
  'Status'
];

export const VENDOR_RESET_TASKS: readonly OnboardingTaskKey[] = ['Poi', 'Mrn', 'Test', 'Status'];

export const VENDOR_CHANGE_QUERY_KEYS: readonly (readonly string[])[] = [
  ...VENDOR_RESET_TASKS.map(task => [QUERY_KEYS.ONBOARDING_TASK, task]),
  [QUERY_KEYS.REPORT_ACKNOWLEDGEMENT],
  ONBOARDING_TASK_DETAILS_QUERY_KEY
];

export const DASHBOARD_TAB = 'dashboard';

export const WORKSHEET_ID = {
  FULL: 'full',
  SERVER_CONNECTION: 'server-connection',
  HSLOC_MAPPINGS: 'hsloc-mappings',
  ENCOUNTER_MAPPINGS: 'encounter-mappings',
  PATIENT_OF_INTEREST: 'patient-of-interest',
  FACILITY_IDENTITY: 'facility-identity'
} as const;

export const WORKSHEET_DOWNLOAD = {
  FULL: {id: WORKSHEET_ID.FULL, fileNameKey: 'tasks.page.worksheetFile.full'},
  SERVER: {id: WORKSHEET_ID.SERVER_CONNECTION, fileNameKey: 'tasks.page.worksheetFile.server'},
  HSLOC: {id: WORKSHEET_ID.HSLOC_MAPPINGS, fileNameKey: 'tasks.page.worksheetFile.hsloc'},
  ENCOUNTER: {id: WORKSHEET_ID.ENCOUNTER_MAPPINGS, fileNameKey: 'tasks.page.worksheetFile.encounter'},
  PATIENT_OF_INTEREST: {id: WORKSHEET_ID.PATIENT_OF_INTEREST, fileNameKey: 'tasks.page.worksheetFile.patientOfInterest'},
  FACILITY_IDENTITY: {id: WORKSHEET_ID.FACILITY_IDENTITY, fileNameKey: 'tasks.page.worksheetFile.facilityIdentity'}
} as const;

export const WORKSHEET_DOWNLOAD_FAILED_KEY = 'tasks.page.downloadWorksheetFailed';

export const VENDOR_WORKSHEETS: readonly string[] = [
  WORKSHEET_ID.FULL,
  WORKSHEET_ID.PATIENT_OF_INTEREST,
  WORKSHEET_ID.FACILITY_IDENTITY
];

export type WorksheetDownload = (typeof WORKSHEET_DOWNLOAD)[keyof typeof WORKSHEET_DOWNLOAD];
export const FHIR_ERRORS_FILE = 'NHSN-Server-Connection-Errors.txt';
export const TEXT_FILE_TYPE = 'text/plain;charset=utf-8';
export const FHIR_SPEC_URL = 'https://www.hl7.org/fhir/R4/index.html';

export const WORKSHEET_IMPORT_ACCEPT = '.xlsx,.xls';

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

export const MONTH_NAMES = [
  'January',
  'February',
  'March',
  'April',
  'May',
  'June',
  'July',
  'August',
  'September',
  'October',
  'November',
  'December'
] as const;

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

/** Values a screen passes as props to the shared components in `fields`; their internals are in the section at the end of this file. */

export const BUTTON_KIND = {TEXT: 'text', ICON: 'icon', TASK: 'task'} as const;

export const BUTTON_SIZE = {MD: 'md', SM: 'sm'} as const;

export const BUTTON_VARIANT = {PRIMARY: 'primary', SECONDARY: 'secondary', TERTIARY: 'tertiary', INVERSE: 'inverse', LINK: 'link'} as const;

/** `aria-haspopup` values; the Help drawer is a dialog. */
export const ARIA_HAS_POPUP = {DIALOG: 'dialog'} as const;

export const DIALOG_PLACEMENT = {CENTER: 'center', SIDE: 'side'} as const;

export const KEYBOARD_KEY = {ESCAPE: 'Escape', TAB: 'Tab'} as const;

export const TABLE_SCOPE_COL = 'col';

export const MOCK_APPLIED_TASKS = [TASK_KEY.SERVER, TASK_KEY.HSLOC, TASK_KEY.ENCOUNTER, TASK_KEY.POI, TASK_KEY.IDENTITY] as const;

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

/** The BFF's task states, as the task list and each task's GET return them. */
export const TASK_DISPLAY_STATUS = {
  NOT_AVAILABLE: 'NotAvailable',
  READY: 'Ready',
  IN_PROGRESS: 'InProgress',
  RECHECK: 'Recheck',
  COMPLETE: 'Complete',
  NEEDS_ATTENTION: 'NeedsAttention'
} as const satisfies Record<string, TaskDisplayStatus>;

export const TASK_COMPLETE = TASK_DISPLAY_STATUS.COMPLETE;

export const TASK_IN_PROGRESS = TASK_DISPLAY_STATUS.IN_PROGRESS;

/** The design's six task states, shared by Chip, StepCard and TaskRail. ERRORS is a started task with errors to fix. */
export const TASK_STATUS = {
  NONE: 'none',
  PROGRESS: 'progress',
  ERRORS: 'errors',
  DONE: 'done',
  ATTENTION: 'attention',
  LOCKED: 'locked'
} as const;

export const ONBOARDING_STATUS = {
  NOT_STARTED: 'NotStarted',
  IN_PROGRESS: 'InProgress',
  COMMITTING: 'Committing',
  COMPLETE: 'Complete',
  COMMIT_FAILED: 'CommitFailed'
} as const satisfies Record<string, OnboardingStatus>;

export const ALERT_TONE = {INFO: 'info', SUCCESS: 'success', WARNING: 'warning', DANGER: 'danger'} as const;

/** A field's inline note under the control; an error is passed separately and wins. */
export const FIELD_NOTE_TONE = {NOTE: 'note', WARNING: 'warning', SUCCESS: 'success'} as const;

export const TEXT_FIELD_TYPE = {
  TEXT: 'text',
  EMAIL: 'email',
  DATE: 'date',
  TIME: 'time',
  SEARCH: 'search',
  PASSWORD: 'password',
  MULTILINE: 'multiline'
} as const;

export const TOAST_TONE = {DEFAULT: 'default', DANGER: 'danger', INFO: 'info', SAVING: 'saving'} as const;

export const RADIO_GROUP_VARIANT = {SEGMENTED: 'segmented', CARDS: 'cards'} as const;

export const CHIP_TONE = {
  NEUTRAL: 'neutral',
  SUCCESS: 'success',
  DANGER: 'danger',
  LOCKED: 'locked',
  INFO: 'info',
  /** No pill: an icon and label in running text, such as the Welcome screen's expert legend. */
  PLAIN: 'plain',
  EXPERT: 'expert'
} as const;

/** The `--nhsn-viz-*` colours a Donut segment can take. */
export const VIZ_TONE = {
  PASSED: 'passed',
  FAILED: 'failed',
  NOT_ELIGIBLE: 'notEligible',
  PATIENT: 'patient',
  LOCATION: 'location',
  ENCOUNTER: 'encounter',
  MEDICATION: 'medication'
} as const;

export const FACILITY_TASK = 'Facility' as const;
export const SERVER_TASK = 'Server' as const;
export const HSLOC_TASK = 'Hsloc' as const;
export const ENCOUNTER_TASK = 'Encounter' as const;

// ---- Internals of the shared components in `fields` (class maps, icon sizes, id suffixes). Screens do not use these. ----

export const BUTTON_VARIANT_CLASS: Record<ButtonVariant, string> = {
  [BUTTON_VARIANT.PRIMARY]: 'nhsn-link__ds-button--primary',
  [BUTTON_VARIANT.SECONDARY]: 'nhsn-link__ds-button--secondary',
  [BUTTON_VARIANT.TERTIARY]: 'nhsn-link__ds-button--tertiary',
  [BUTTON_VARIANT.INVERSE]: 'nhsn-link__ds-button--inverse',
  [BUTTON_VARIANT.LINK]: 'nhsn-link__ds-button--link'
};

export const BUTTON_SIZE_CLASS: Record<ButtonSize, string> = {
  [BUTTON_SIZE.MD]: '',
  [BUTTON_SIZE.SM]: ' nhsn-link__ds-button--sm'
};

export const ICON_NAME = {
  ALERT: 'alert',
  ARROW_LEFT: 'arrowLeft',
  ARROW_RIGHT: 'arrowRight',
  BUILDING: 'building',
  CHECK: 'check',
  CIRCLE: 'circle',
  CLOCK: 'clock',
  EDIT: 'edit',
  EXPERT_IT_EHR: 'expertItEhr',
  EXPERT_MAPPING: 'expertMapping',
  EXPERT_QUALITY: 'expertQuality',
  CLOSE: 'close',
  DATABASE: 'database',
  DOWNLOAD: 'download',
  FILE: 'file',
  FLAG: 'flag',
  HELP: 'help',
  INFO: 'info',
  LIST: 'list',
  LOADER: 'loader',
  LOCK: 'lock',
  MINUS: 'minus',
  OPEN_DRAWER: 'openDrawer',
  PANEL: 'panel',
  PLUS: 'plus',
  REFRESH: 'refresh',
  SEARCH: 'search',
  UPLOAD: 'upload',
  USER: 'user',
  EYE: 'eye',
  MAP_PIN: 'mapPin',
  TRASH: 'trash',
  USERS: 'users'
} as const satisfies Record<string, IconName>;

export const BUTTON_ICON_SIZE = 18;

export const LINK_ICON_SIZE = 16;

export const FINISH_ICON_SIZE = 14;

export const LINK_VARIANT = {CHIP: 'chip', INLINE: 'inline'} as const;
export type LinkVariant = (typeof LINK_VARIANT)[keyof typeof LINK_VARIANT];

export const DIALOG_PLACEMENT_CLASS: Record<DialogPlacement, string> = {
  [DIALOG_PLACEMENT.CENTER]: '',
  [DIALOG_PLACEMENT.SIDE]: ' nhsn-link__ds-dialog-panel--side'
};

/** What Tab can land on inside a dialog, for keeping focus there. */
export const DIALOG_FOCUSABLE =
  'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), summary, [tabindex]:not([tabindex="-1"])';

/** Suffixes on a field's own id for the elements `aria-describedby` and `aria-labelledby` point at. */
export const FIELD_ID_SUFFIX = {HINT: '-hint', MESSAGE: '-message', LABEL: '-label', COUNT: '-count', DETAIL: '-detail'} as const;

/** Joins a component's own id to a part's key to make the part's id, for example a radio option's. */
export const ID_SEPARATOR = '-';

/** Between two counts, as in "3 / 10". */
export const COUNT_SEPARATOR = ' / ';

export const TEXT_FIELD_DEFAULT_ROWS = 5;

export const FIELD_NOTE_ICON_SIZE = 14;

export const FIELD_NOTE_TONE_CLASS: Record<FieldNoteTone, string> = {
  [FIELD_NOTE_TONE.NOTE]: 'nhsn-link__ds-field-message--note',
  [FIELD_NOTE_TONE.WARNING]: 'nhsn-link__ds-field-message--warning',
  [FIELD_NOTE_TONE.SUCCESS]: 'nhsn-link__ds-field-message--success'
};

export const FIELD_NOTE_TONE_ICON: Record<FieldNoteTone, IconName> = {
  [FIELD_NOTE_TONE.NOTE]: ICON_NAME.INFO,
  [FIELD_NOTE_TONE.WARNING]: ICON_NAME.ALERT,
  [FIELD_NOTE_TONE.SUCCESS]: ICON_NAME.CHECK
};

export const ALERT_ICON_SIZE = 22;

export const ALERT_TONE_CLASS: Record<AlertTone, string> = {
  [ALERT_TONE.INFO]: 'nhsn-link__ds-alert--info',
  [ALERT_TONE.SUCCESS]: 'nhsn-link__ds-alert--success',
  [ALERT_TONE.WARNING]: 'nhsn-link__ds-alert--warning',
  [ALERT_TONE.DANGER]: 'nhsn-link__ds-alert--danger'
};

export const ALERT_TONE_ICON: Record<AlertTone, IconName> = {
  [ALERT_TONE.INFO]: ICON_NAME.INFO,
  [ALERT_TONE.SUCCESS]: ICON_NAME.CHECK,
  [ALERT_TONE.WARNING]: ICON_NAME.ALERT,
  [ALERT_TONE.DANGER]: ICON_NAME.ALERT
};

/** The package `MessageContainer` type for each tone. */
export const ALERT_TONE_TYPE: Record<AlertTone, 'info' | 'success' | 'warning' | 'error'> = {
  [ALERT_TONE.INFO]: 'info',
  [ALERT_TONE.SUCCESS]: 'success',
  [ALERT_TONE.WARNING]: 'warning',
  [ALERT_TONE.DANGER]: 'error'
};

/** Tones the user must act on are announced at once (`role="alert"`); the rest politely. */
export const ALERT_ASSERTIVE_TONES: readonly AlertTone[] = [ALERT_TONE.WARNING, ALERT_TONE.DANGER];

export const TOAST_ICON_SIZE = 18;

export const TOAST_TONE_ICON: Record<ToastTone, IconName> = {
  [TOAST_TONE.DEFAULT]: ICON_NAME.CHECK,
  [TOAST_TONE.DANGER]: ICON_NAME.ALERT,
  [TOAST_TONE.INFO]: ICON_NAME.INFO,
  [TOAST_TONE.SAVING]: ICON_NAME.LOADER
};

export const TOOLTIP_ICON_SIZE = 14;

/** An icon drawn inside a text box, such as the search glass. */
export const INPUT_ICON_SIZE = 18;

/** Types the design draws at a fixed narrow width, not the column's. */
export const TEXT_FIELD_NARROW_TYPES: ReadonlySet<TextFieldType> = new Set([TEXT_FIELD_TYPE.DATE, TEXT_FIELD_TYPE.TIME]);

/** Kendo number format for a whole number. */
export const STEPPER_NUMBER_FORMAT = 'n0';

/** The rail's and step card's mark; a chip draws it at CHIP_ICON_SIZE. */
export const STATUS_ICON_SIZE = 20;

export const STATUS_ICON_CLASS: Record<TaskStatus, string> = {
  [TASK_STATUS.NONE]: 'nhsn-link__ds-status--none',
  [TASK_STATUS.PROGRESS]: 'nhsn-link__ds-status--progress',
  [TASK_STATUS.ERRORS]: 'nhsn-link__ds-status--errors',
  [TASK_STATUS.DONE]: 'nhsn-link__ds-status--done',
  [TASK_STATUS.ATTENTION]: 'nhsn-link__ds-status--attention',
  [TASK_STATUS.LOCKED]: 'nhsn-link__ds-status--locked'
};

/** Each state's glyph; In progress and Errors to fix draw a half-filled dot instead. */
export const STATUS_ICON_GLYPH: Partial<Record<TaskStatus, IconName>> = {
  [TASK_STATUS.NONE]: ICON_NAME.CIRCLE,
  [TASK_STATUS.DONE]: ICON_NAME.CHECK,
  [TASK_STATUS.ATTENTION]: ICON_NAME.ALERT,
  [TASK_STATUS.LOCKED]: ICON_NAME.LOCK
};

export const CHIP_ICON_SIZE = 14;

/** A CheckboxGroup offers Select all and Clear from this many options, and sets them in two columns from the second. */
export const CHECKBOX_GROUP_BULK_MIN_OPTIONS = 5;
export const CHECKBOX_GROUP_TWO_COLUMN_MIN_OPTIONS = 6;

export const STEP_CARD_ICON_SIZE = 14;

/** An expert's glyph on a StepCard task row. */
export const STEP_CARD_SUPPORT_ICON_SIZE = 14;

export const CHIP_TONE_CLASS: Record<ChipTone, string> = {
  [CHIP_TONE.NEUTRAL]: 'nhsn-link__ds-chip--neutral',
  [CHIP_TONE.SUCCESS]: 'nhsn-link__ds-chip--success',
  [CHIP_TONE.DANGER]: 'nhsn-link__ds-chip--danger',
  [CHIP_TONE.LOCKED]: 'nhsn-link__ds-chip--locked',
  [CHIP_TONE.INFO]: 'nhsn-link__ds-chip--info',
  [CHIP_TONE.PLAIN]: 'nhsn-link__ds-chip--plain',
  [CHIP_TONE.EXPERT]: 'nhsn-link__ds-chip--expert'
};

export const TASK_STATUS_CHIP_TONE: Record<TaskStatus, ChipTone> = {
  [TASK_STATUS.NONE]: CHIP_TONE.NEUTRAL,
  [TASK_STATUS.PROGRESS]: CHIP_TONE.NEUTRAL,
  [TASK_STATUS.ERRORS]: CHIP_TONE.DANGER,
  [TASK_STATUS.DONE]: CHIP_TONE.SUCCESS,
  [TASK_STATUS.ATTENTION]: CHIP_TONE.DANGER,
  [TASK_STATUS.LOCKED]: CHIP_TONE.LOCKED
};

export const RADIO_GROUP_VARIANT_CLASS: Record<RadioGroupVariant, string> = {
  [RADIO_GROUP_VARIANT.SEGMENTED]: 'nhsn-link__ds-radio-group--segmented',
  [RADIO_GROUP_VARIANT.CARDS]: 'nhsn-link__ds-radio-group--cards'
};

export const VIZ_TONE_CLASS: Record<VizTone, string> = {
  [VIZ_TONE.PASSED]: 'nhsn-link__ds-viz--passed',
  [VIZ_TONE.FAILED]: 'nhsn-link__ds-viz--failed',
  [VIZ_TONE.NOT_ELIGIBLE]: 'nhsn-link__ds-viz--not-eligible',
  [VIZ_TONE.PATIENT]: 'nhsn-link__ds-viz--patient',
  [VIZ_TONE.LOCATION]: 'nhsn-link__ds-viz--location',
  [VIZ_TONE.ENCOUNTER]: 'nhsn-link__ds-viz--encounter',
  [VIZ_TONE.MEDICATION]: 'nhsn-link__ds-viz--medication'
};

/** The design's donut: 124px across with an 11px ring. */
export const DONUT_SIZE = 124;
export const DONUT_STROKE = 11;

export const BAND_ICON_SIZE = 22;

export const PAGE_HEADER_ICON_SIZE = 16;

export const APP_HEADER_ICON_SIZE = 18;

export const TASK_RAIL_ICON_SIZE = 20;

export const RADIO_CARD_ICON_SIZE = 18;

/** Pages either side of the current one in the DataTable pager. */
export const PAGER_SPAN = 2;

/** The `Option` fields the Kendo lists key and label their items by. */
export const OPTION_KEY = 'value' satisfies keyof Option;
export const OPTION_TEXT = 'label' satisfies keyof Option;

export const PAGER_ICON_SIZE = 16;

export const SELECT_SCROLL_END_THRESHOLD = 24;

export const MAPPING_TABLE_PAGE_SIZE = 12;

export const SELECT_POPUP_MARKER_PREFIX = 'nhsn-link__ds-select-popup--';
export const SELECT_POPUP_MARKER_STRIP = /[^a-zA-Z0-9_-]/g;
export const SELECT_POPUP_CLASS = 'nhsn-link__ds-select-popup';
export const SELECT_POPUP_ROOT_SELECTOR = '.nhsn-link';
export const COMBOBOX_CLEAR_SELECTOR = '.k-clear-value';
export const COMBOBOX_OPEN_KEYS: ReadonlyArray<string> = ['ArrowUp', 'ArrowDown'];
export const DROPDOWN_OPEN_KEYS: ReadonlyArray<string> = [...COMBOBOX_OPEN_KEYS, 'ArrowLeft', 'ArrowRight', 'Home', 'End'];

export const TABLE_ROW_SELECTOR = 'tbody tr';
export const TEXT_INPUT_SELECTOR = 'input, textarea';

/** The field each DataTable row carries its stable key in, for the Kendo Grid. */
export const DATA_TABLE_ROW_KEY = '__nhsnRowKey';

export const TASK_RAIL_SEGMENT_CLASS: Record<TaskStatus, string> = {
  [TASK_STATUS.NONE]: 'nhsn-link__ds-task-rail-segment',
  [TASK_STATUS.PROGRESS]: 'nhsn-link__ds-task-rail-segment nhsn-link__ds-task-rail-segment--progress',
  [TASK_STATUS.ERRORS]: 'nhsn-link__ds-task-rail-segment nhsn-link__ds-task-rail-segment--attention',
  [TASK_STATUS.DONE]: 'nhsn-link__ds-task-rail-segment nhsn-link__ds-task-rail-segment--done',
  [TASK_STATUS.ATTENTION]: 'nhsn-link__ds-task-rail-segment nhsn-link__ds-task-rail-segment--attention',
  [TASK_STATUS.LOCKED]: 'nhsn-link__ds-task-rail-segment'
};

/** The field each DataTable row carries its error flag in, for the row's invalid look. */
export const DATA_TABLE_INVALID_KEY = '__nhsnRowInvalid';

// ---- Types derived from the constants above. ----

type ValueOf<T> = T[keyof T];

export type TaskStatus = ValueOf<typeof TASK_STATUS>;
export type AlertTone = ValueOf<typeof ALERT_TONE>;
export type ButtonKind = ValueOf<typeof BUTTON_KIND>;
export type ButtonSize = ValueOf<typeof BUTTON_SIZE>;
export type ButtonVariant = ValueOf<typeof BUTTON_VARIANT>;
export type DialogPlacement = ValueOf<typeof DIALOG_PLACEMENT>;
export type FieldNoteTone = ValueOf<typeof FIELD_NOTE_TONE>;
export type TextFieldType = ValueOf<typeof TEXT_FIELD_TYPE>;
export type ToastTone = ValueOf<typeof TOAST_TONE>;
export type RadioGroupVariant = ValueOf<typeof RADIO_GROUP_VARIANT>;
export type ChipTone = ValueOf<typeof CHIP_TONE>;
export type VizTone = ValueOf<typeof VIZ_TONE>;

/** A note under a field, such as "Located · 18 patients". */
export interface FieldNote {
  tone: FieldNoteTone;
  /** Already translated. */
  text: string;
}

export interface Option<T extends string = string> {
  value: T;
  /** Already translated. */
  label: string;
}
