import type {CensusReviewAnswer, IdentityMethod} from '../api/contracts';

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
