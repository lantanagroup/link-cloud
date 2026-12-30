import type {OnboardingTaskKey} from '../../../api/contracts';
import {MAPPING_TABLE_PAGE_SIZE} from '../../../shared/appConstants';

export const HSLOC_DEPENDENTS = ['Test'] as const satisfies readonly OnboardingTaskKey[];

export const HSLOC_REFERENCE_PAGE_SIZE = MAPPING_TABLE_PAGE_SIZE;

export const HSLOC_PICKER_PAGE_SIZE = 50;

export const HSLOC_SEARCH_DEBOUNCE_MS = 300;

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

export const HSLOC_COLUMN_WIDTH = {
  CODE: '13%',
  SYSTEM: '26%',
  VALUE: '17%',
  REMOVE: '56px'
} as const;

export const HSLOC_ROW_KEY = 'rowKey';

export const HSLOC_ROW_INVALID = 'invalid';

export const HSLOC_CELL_KEY_SEPARATOR = ':';

export const HSLOC_ROW_ID_PREFIX = 'row-';

export const HSLOC_PICKER_ID_PREFIX = 'hsloc-';

export const HSLOC_QUERY_SCOPE = {
  PICKER: 'picker',
  REFERENCE: 'reference'
} as const;

export const HSLOC_REFERENCE_COLUMN = {
  CODE: 'code',
  DESCRIPTION: 'description',
  CDC_LABEL: 'cdcLabel',
  MAPPED_FROM: 'mappedFrom'
} as const;

export const HSLOC_MAPPED_FROM_SEPARATOR = ', ';

export const HSLOC_REFERENCE_CODE_WIDTH = '120px';

export const HSLOC_REFERENCE_ROW_KEY = 'codeKey';
