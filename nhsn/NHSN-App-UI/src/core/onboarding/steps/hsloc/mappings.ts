import type {HslocTaskRow, HslocTaskValues} from '../../../api/contracts';
import {HSLOC_ROW_FIELD} from './constants';

const FIELDS = Object.values(HSLOC_ROW_FIELD);

export function isBlankRow(row: HslocTaskRow | undefined): boolean {
  return FIELDS.every(field => !row?.[field]?.trim());
}

export function mappingsFingerprint(values: HslocTaskValues): string {
  return JSON.stringify((values.mappings ?? []).map(row => FIELDS.map(field => row[field]?.trim() ?? '')));
}

export function mappedFrom(rows: readonly HslocTaskRow[]): Map<string, string[]> {
  const sources = new Map<string, string[]>();
  rows.forEach(row => {
    const code = row.hslocCode?.trim();
    const source = row.sourceCode?.trim();
    if (code && source) {
      sources.set(code, [...(sources.get(code) ?? []), source]);
    }
  });
  return sources;
}
