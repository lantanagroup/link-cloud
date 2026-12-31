import type {ReactNode, RefObject} from 'react';
import type {HslocTaskRow, OnboardingTaskDetail, OnboardingTaskState} from '../../../api/contracts';
import type {HSLOC_TASK} from '../../../shared/appConstants';
import type {TaskForm} from '../../tasks/useTaskForm';
import type {HSLOC_ROW_FIELD} from './constants';

export type HslocForm = TaskForm<typeof HSLOC_TASK>;

export type HslocRowField = (typeof HSLOC_ROW_FIELD)[keyof typeof HSLOC_ROW_FIELD];

export interface HslocStepProps {
  facilityId: string;
  header?: ReactNode;
  task: OnboardingTaskDetail<typeof HSLOC_TASK>;
  onSaved: (tasks: OnboardingTaskState[]) => void;
  onMoreInHelp?: () => void;
  onUploadWorksheet?: () => void;
}

export interface HslocRows {
  mappings: HslocTaskRow[];
  rowKey: (index: number) => string;
  rowError: (index: number, field: HslocRowField) => string | undefined;
  leaveCell: (index: number, field: HslocRowField) => void;
  setCell: (index: number, field: HslocRowField, value: string) => void;
  revealAll: () => void;
  addRow: () => void;
  removeRow: (index: number) => void;
  replaceAll: (rows: HslocTaskRow[]) => void;
}

export interface HslocMappingsSectionProps {
  rows: HslocRows;
  tableRef: RefObject<HTMLDivElement>;
  actionsRef: RefObject<HTMLDivElement>;
  table: {
    page: number;
    pageSize: number;
    totalCount: number;
    setPage: (page: number) => void;
    pageIndices: number[];
  };
  mappingsError?: string;
  onOpenReference: () => void;
}
