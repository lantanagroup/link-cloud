import type {ReportingFrequency, ReportingPlanRow} from '../../../api/contracts';

const FREQUENCY_TYPE_KEY: Partial<Record<ReportingFrequency, string>> = {
  Daily: 'daily',
  Monthly: 'monthly'
};

export interface PlanMeasureCell {
  name: string;
  /** Key under onboarding:facility.dmrp.types, or undefined for a frequency with no label (shown as is). */
  typeKey?: string;
  /** The frequency itself, when it has no typeKey; null when the plan gives none. */
  frequency: ReportingFrequency | null;
}

export interface PlanRowView {
  key: string;
  month: string;
  year: number;
  measures: PlanMeasureCell[];
}

/** One row per reporting month, as the BFF sends them; each month lists its measures with their type. */
export function toPlanRows(rows: readonly ReportingPlanRow[]): PlanRowView[] {
  return rows.map(row => ({
    key: `${row.year}-${row.monthNumber ?? row.month}`,
    month: row.month,
    year: row.year,
    measures: row.measures.map(measure => ({
      name: measure.name,
      typeKey: measure.frequency ? FREQUENCY_TYPE_KEY[measure.frequency] : undefined,
      frequency: measure.frequency
    }))
  }));
}
