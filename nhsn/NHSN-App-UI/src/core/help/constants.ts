import {ROUTE_ID, type RouteId} from '../routing/constants';
import {TASK_STATUS, WORKSHEET_DOWNLOAD, type TaskKey, type TaskStatus, type WorksheetDownload} from '../shared/appConstants';
import type {HelpTab} from '../shared/types';
import type {TicketCategory} from './types';

/* ============================================================================
 * Everything the Help panel names with a literal lives here, by section.
 * CSS class names stay in the JSX: styles.test.ts reads them from the .tsx files.
 * ========================================================================== */

/* ------------------------------------------------------------------ tabs and steps */

export const HELP_STEPS = [1, 2, 3] as const;

export const HELP_STEP_FIELD = {STEP: 'step', COUNT: 'count', EXPERTS: 'experts'} as const;

/** The tab the panel opens on. The tabs themselves are `HELP_TABS` in `shared/appConstants.ts`. */
export const HELP_DEFAULT_TAB: HelpTab = 'faqs';

/** The ticket form: a view of the FAQs tab, reached from Still need help, with a Back link. */
export const HELP_TICKET_VIEW = 'ticket';

export const HELP_EXPERT_ICON_SIZE = 18;
export const HELP_GUIDANCE_ICON_SIZE = 18;
export const HELP_STEP_CARD_ICON_SIZE = 18;

export const HELP_TASK_FIELD = {TASK: 'task'} as const;

/** A task in this status is locked; the panel offers no Go to button for it. */
export const HELP_TASK_LOCKED: TaskStatus = TASK_STATUS.LOCKED;
export const HELP_TASK_DONE: TaskStatus = TASK_STATUS.DONE;

/** Steps whose tasks are done in order (steps 1 and 3); step 2's can be done in any order. */
export const HELP_ORDERED_STEPS: readonly number[] = [1, 3];

/** A `ref` that focuses its element as it appears. It is one function, so React calls it on attach only. */
export const focusOnMount = (element: HTMLElement | null) => element?.focus();

/* ------------------------------------------------------------------ glossary */

export const GLOSSARY_TERMS = [
  'fhir',
  'hsloc',
  'encounterType',
  'mrn',
  'censusPull',
  'dqm',
  'preQualification',
  'acquisitionLog',
  'queryPlan'
] as const;

/* ------------------------------------------------------------------ worksheets */

export const WORKBOOK_STEPS = ['download', 'share', 'upload'] as const;

/** The workbook's tabs, one per task that has a worksheet. */
export const WORKBOOK_TABS = ['connection', 'locations', 'encounters', 'patientLists', 'facility', 'mrn'] as const;

export const WORKBOOK_DOWNLOADS = ['downloadWorkbook', 'downloadFullWorkbook'] as const;

export const ROUTE_WORKSHEET: Partial<Record<RouteId, WorksheetDownload>> = {
  [ROUTE_ID.SERVER]: WORKSHEET_DOWNLOAD.SERVER,
  [ROUTE_ID.HSLOC]: WORKSHEET_DOWNLOAD.HSLOC,
  [ROUTE_ID.ENCOUNTER]: WORKSHEET_DOWNLOAD.ENCOUNTER,
  [ROUTE_ID.POI]: WORKSHEET_DOWNLOAD.PATIENT_OF_INTEREST
};

/* ------------------------------------------------------------------ ticket form */

export const TICKET_FIELD = {
  NAME: 'name',
  EMAIL: 'email',
  TASK: 'task',
  CATEGORY: 'category',
  SUBJECT: 'subject',
  DESCRIPTION: 'description'
} as const;

export const TICKET_CATEGORIES: readonly TicketCategory[] = ['technical', 'question', 'plan', 'accuracy', 'other'];
export const TICKET_DEFAULT_CATEGORY: TicketCategory = 'question';
export const TICKET_TASK_GENERAL = 'general';

export const TICKET_SUBMITTED_FIELD = {NUMBER: 'number', EMAIL: 'email'} as const;

export const TICKET_SUBJECT_MAX = 120;
export const TICKET_DESCRIPTION_MAX = 2000;
export const TICKET_DESCRIPTION_ROWS = 6;

export const TICKET_ERROR = {
  NAME: 'name',
  EMAIL_REQUIRED: 'emailRequired',
  EMAIL_INVALID: 'emailInvalid',
  SUBJECT: 'subject',
  DESCRIPTION: 'description'
} as const;

export const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/* ------------------------------------------------------------------ translation keys (namespace: onboarding) */

export const HELP_TEXT = {
  label: 'help.label',
  region: 'help.region',
  close: 'common:actions.close',
  tab: (tab: HelpTab) => `help.tabs.${tab}`,

  guidanceTitle: 'help.guidance.title',
  guidanceItemTitle: (key: string) => `help.guidance.items.${key}.title`,
  guidanceItemText: (key: string) => `help.guidance.items.${key}.text`,

  stepsTitle: 'help.step.sectionTitle',
  stepsHint: 'help.step.chooseHint',
  stepsEmpty: 'help.step.emptyHint',
  stepsList: 'help.step.listLabel',
  stepCardLabel: 'help.stepLabel',
  stepOverline: 'help.step.overline',
  stepTitle: (step: number) => `help.step.titles.${step}`,
  stepDescription: (step: number) => `help.step.descriptions.${step}`,
  goToTask: 'help.step.goTo',
  taskDoneLabel: 'help.step.doneWhen',
  taskWhoLabel: 'help.step.whoCanHelp',

  taskLabel: (task: TaskKey) => `help.tasks.${task}.label`,
  taskLead: (task: TaskKey) => `help.tasks.${task}.lead`,
  taskDone: (task: TaskKey) => `help.tasks.${task}.done`,
  taskWho: (task: TaskKey) => `help.tasks.${task}.who`,

  faqsTitle: 'help.faqsTitle',
  faqQuestion: (id: number) => `help.faqs.${id}.q`,
  faqAnswer: (id: number) => `help.faqs.${id}.a`,

  glossaryTitle: 'help.glossary.title',
  glossaryTerm: (id: string) => `help.glossary.terms.${id}.term`,
  glossaryDefinition: (id: string) => `help.glossary.terms.${id}.definition`,

  stillNeedHelpTitle: 'help.stillNeedHelp.title',
  stillNeedHelpText: 'help.stillNeedHelp.text',
  stillNeedHelpButton: 'help.stillNeedHelp.button',

  expertsTitle: 'help.expertsView.title',
  expertsIntro: 'help.expertsView.intro',
  expertsOutro: 'help.expertsView.outro',
  expertName: (kind: string) => `help.expertsView.${kind}.name`,
  expertRole: (kind: string) => `help.expertsView.${kind}.role`,

  worksheetsIntro: 'help.worksheetsView.intro',
  worksheetsStepVerb: (id: string) => `help.worksheetsView.steps.${id}.verb`,
  worksheetsStepText: (id: string) => `help.worksheetsView.steps.${id}.text`,
  worksheetsTableLabel: 'help.worksheetsView.tableLabel',
  worksheetsTabColumn: 'help.worksheetsView.tabColumn',
  worksheetsWhoColumn: 'help.worksheetsView.whoColumn',
  workbookTabName: (id: string) => `help.worksheetsView.workbookTabs.${id}.name`,
  workbookTabWho: (id: string) => `help.worksheetsView.workbookTabs.${id}.who`,
  worksheetsDownload: (key: string) => `help.worksheetsView.${key}`,
  worksheetsLocked: 'dashboard.packet.locked',
  worksheetsCsvNote: 'help.worksheetsView.csvNote',

  ticketBack: 'help.ticket.back',
  ticketTitle: 'help.ticket.title',
  ticketIntro: 'help.ticket.intro',
  ticketFacility: 'help.ticket.facility',
  ticketEhr: 'help.ticket.ehr',
  ticketEhrNotSelected: 'help.ticket.ehrNotSelected',
  ticketName: 'help.ticket.name',
  ticketNamePlaceholder: 'help.ticket.namePlaceholder',
  ticketEmail: 'help.ticket.email',
  ticketEmailPlaceholder: 'help.ticket.emailPlaceholder',
  ticketTask: 'help.ticket.task',
  ticketCategory: 'help.ticket.category',
  ticketSubject: 'help.ticket.subject',
  ticketSubjectPlaceholder: 'help.ticket.subjectPlaceholder',
  ticketDescription: 'help.ticket.description',
  ticketDescriptionPlaceholder: 'help.ticket.descriptionPlaceholder',
  ticketSubmit: 'help.ticket.submit',
  ticketNotConnected: 'help.ticket.notConnected',
  ticketSubmitFailed: 'help.ticket.submitFailed',
  ticketSubmittedTitle: 'help.ticket.submittedTitle',
  ticketSubmittedBody: 'help.ticket.submittedBody',
  ticketAnother: 'help.ticket.another',
  ticketToast: 'help.ticket.toast',
  ticketError: (code: string) => `help.ticket.errors.${code}`,
  ticketTaskName: (task: string) => (task === TICKET_TASK_GENERAL ? 'help.ticket.tasks.general' : `help.tasks.${task}.label`),
  ticketCategoryName: (category: string) => `help.ticket.categories.${category}`
} as const;
