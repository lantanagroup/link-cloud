import type {CensusListKey} from '../../../api/contracts';

export const POI_FIELD = {
  LIST_IDS: 'patientListIds',
  FREQUENCY: 'acquisitionFrequency'
} as const;

export function listIdPath(key: CensusListKey): string {
  return `${POI_FIELD.LIST_IDS}.${key}`;
}
