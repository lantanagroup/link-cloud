import type {ReactNode} from 'react';
import type {EncounterTaskRow, OnboardingTaskDetail, OnboardingTaskState} from '../../../api/contracts';
import type {ENCOUNTER_TASK} from '../../../shared/appConstants';
import type {EncounterCode} from '../../../api/contracts';
import type {CODE_SYSTEM} from './encounter.constants';
import type {TaskForm} from '../../tasks/useTaskForm';

export interface ErrorMessageKey {
  key: string;
  values?: Record<string, string | number>;
}

export interface GroupRow {
  row: EncounterTaskRow;
  /** Position in `mappings`; the next free position for a row not yet saved. */
  index: number;
}

export interface EncounterGroup {
  system: string;
  rows: GroupRow[];
}

export interface TargetReference {
  system: string;
  code: string;
}

export interface EncounterStepProps {
  facilityId: string;
  /** The onboarding header, above the page title. */
  header?: ReactNode;
  task: OnboardingTaskDetail<typeof ENCOUNTER_TASK>;
  onSaved: (tasks: OnboardingTaskState[]) => void;
  onMoreInHelp?: () => void;
  /** TODO(worksheets): does nothing until the download is wired. */
  onDownloadWorksheet?: () => void;
  /** TODO(worksheets): does nothing until the import is wired. */
  onUploadWorksheet?: () => void;
}

export interface GroupSectionProps {
  form: TaskForm<typeof ENCOUNTER_TASK>;
  group: EncounterGroup;
  /** Position among the groups. */
  position: number;
  issueRow: {index: number} | null;
  onBrowse: () => void;
  onRemoveSystem: (position: number) => void;
  onRemoveRow: (index: number) => void;
}

export type CodeSystemFilter = (typeof CODE_SYSTEM)[keyof typeof CODE_SYSTEM];

export interface TargetCellProps {
  /** Already translated; names the typeahead, for example "CPT or SNOMED code, mapping 1". */
  label: string;
  /** The row's stored `<system>|<code>`; empty while nothing is chosen. */
  value: string;
  /** The stored meaning of `value`, to show it when it is not in the current search result. */
  display?: string;
  error?: string;
  onSelect: (code: EncounterCode) => void;
  /** The text or clear button emptied the choice. */
  onClear: () => void;
  onBlur: () => void;
  /** Draws the list over the table instead of inside the cell, which the table's scroll region would clip. */
  popupContainer?: HTMLElement | null;
}
