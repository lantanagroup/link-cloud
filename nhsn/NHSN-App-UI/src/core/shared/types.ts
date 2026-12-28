import {HELP_TABS} from './appConstants';

/** A tab of the Help drawer. */
export type HelpTab = (typeof HELP_TABS)[number];

export type Translate = (key: string, options?: Record<string, unknown>) => string;
