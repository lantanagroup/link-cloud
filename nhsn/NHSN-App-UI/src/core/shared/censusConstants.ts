import type {CensusListKey} from '../api/contracts';

/** The six Epic patient-list slots, in the order the screen shows them. The BFF's CensusListKeys.All holds the same list. */
export const CENSUS_LIST_KEYS: readonly CensusListKey[] = [
  'admit-lt-24',
  'admit-24-to-48',
  'admit-gt-48',
  'discharge-lt-24',
  'discharge-24-to-48',
  'discharge-gt-48'
];
