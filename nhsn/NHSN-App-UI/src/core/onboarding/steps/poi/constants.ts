import type {CensusListKey} from '../../../api/contracts';
import {CENSUS_LIST_KEYS} from '../../../shared/censusConstants';

export const POI_TASK = 'Poi' as const;

export const POI_STEP = 2;

export const POI_FIELD = {
  LIST_IDS: 'patientListIds',
  FREQUENCY: 'acquisitionFrequency'
} as const;

export const POI_LIST_GROUPS = ['admit', 'discharge'] as const;

export function listIdPath(key: CensusListKey): string {
  return `${POI_FIELD.LIST_IDS}.${key}`;
}

export function listKeysIn(group: (typeof POI_LIST_GROUPS)[number]): CensusListKey[] {
  return CENSUS_LIST_KEYS.filter(key => key.startsWith(group));
}
