import {MAPPING_TABLE_PAGE_SIZE} from '../../../shared/appConstants';

/** The dashboard stage the HSLOC task sits in. */
export const HSLOC_STEP = 2;

/** Codes per page in the HSLOC Reference Table; paged by the server. */
export const HSLOC_REFERENCE_PAGE_SIZE = MAPPING_TABLE_PAGE_SIZE;

/** Codes the picker loads per request; the next page loads when its list is scrolled to the end. */
export const HSLOC_PICKER_PAGE_SIZE = 50;

/** The task's list of rows, as the BFF names it in error paths (`mappings[3].hslocCode`). */
export const HSLOC_MAPPINGS = 'mappings';

export const HSLOC_ROW_FIELD = {
  CODE: 'sourceCode',
  SYSTEM: 'identifierSystem',
  VALUE: 'identifierValue',
  HSLOC: 'hslocCode'
} as const;

export const HSLOC_COLUMN = {
  ...HSLOC_ROW_FIELD,
  REMOVE: 'remove'
} as const;
