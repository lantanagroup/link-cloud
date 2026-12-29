import type {OnboardingTaskDetail, Timezone, UserInfoResponse} from '../../../api/contracts';
import type {DataTableColumn} from '../../../fields';
import type {TaskId} from '../../taskSteps';
import type {SUMMARY_TASKS} from './constants';

export type SummaryTask = (typeof SUMMARY_TASKS)[number];

export interface SummaryRow {
  label: string;
  value?: string;
  wide?: boolean;
}

export type SummaryCell = string | undefined;

export interface SummaryTable {
  title: string;
  columns: DataTableColumn[];
  rows: Array<Record<string, SummaryCell>>;
}

export interface SummarySection {
  task: SummaryTask;
  rows: SummaryRow[];
  tables: SummaryTable[];
}

export interface SummaryInput {
  user: UserInfoResponse;
  details: ReadonlyMap<TaskId, OnboardingTaskDetail | undefined>;
  timeZones?: readonly Timezone[];
}
