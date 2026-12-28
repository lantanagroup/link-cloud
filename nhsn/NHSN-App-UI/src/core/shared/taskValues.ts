import type {CensusListKey, CensusReviewAnswer, IdentityMethod} from '../api/contracts';

export const CENSUS_LIST_KEYS: readonly CensusListKey[] = [
  'admit-lt-24',
  'admit-24-to-48',
  'admit-gt-48',
  'discharge-lt-24',
  'discharge-24-to-48',
  'discharge-gt-48'
];

export const CENSUS_REVIEW_VALID = 'Valid' satisfies CensusReviewAnswer;

export const IDENTITY_METHOD = {
  MANAGING_ORG: 'managing-org',
  LOCATION_TYPE: 'location-type',
  LOCATION_IDENTIFIER: 'location-identifier',
  CUSTOM_FHIR_PATH: 'custom-fhir-path'
} as const satisfies Record<string, IdentityMethod>;

const TIME_ZONE_WORD_SEPARATOR = /_/g;

export function timeZoneName(zone: string): string {
  return zone.replace(TIME_ZONE_WORD_SEPARATOR, ' ');
}
