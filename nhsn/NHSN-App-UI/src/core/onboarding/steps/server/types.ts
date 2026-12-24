import type {ReactNode} from 'react';
import type {OnboardingTaskDetail, OnboardingTaskState, ServerTaskValues, TaskDisplayStatus} from '../../../api/contracts';
import type {FieldBinding} from '../../tasks/useTaskForm';
import type {ChipTone, SERVER_TASK, TaskStatus} from '../../../shared/appConstants';
import type {LAG_PARTS, PULL_WINDOW, RECHECK} from './constants';

export type LagPart = (typeof LAG_PARTS)[number];

export type LagParts = Record<LagPart, number>;

export type LagDraft = Partial<Record<LagPart, number | ''>>;

export interface ErrorMessageKey {
  key: string;
  values?: Record<string, number>;
}

export interface HeaderStatus {
  status: TaskStatus;
  labelKey: string;
  tone?: ChipTone;
}

export interface HeaderStatusInput {
  taskStatus: TaskDisplayStatus;
  edited: boolean;
  ready: boolean;
  errorCount: number;
}

export type PullWindowState = (typeof PULL_WINDOW)[keyof typeof PULL_WINDOW];

export type RecheckReason = (typeof RECHECK)[keyof typeof RECHECK];

export interface ConnectionOutcome {
  valuesKey: string;
  /** Unknown for a test read as out of date. */
  url?: string;
  testedOn: string;
  success: boolean;
  messageKey?: string;
  detail?: string;
  requestFailed?: boolean;
}

export interface ServerStepProps {
  facilityId: string;
  /** The onboarding header, above the page title. */
  header?: ReactNode;
  task: OnboardingTaskDetail<typeof SERVER_TASK>;
  onSaved: (tasks: OnboardingTaskState[]) => void;
  onMoreInHelp?: () => void;
  /** Does nothing until the download is wired. */
  onDownloadWorksheet?: () => void;
  /** Does nothing until the import is wired. */
  onUploadWorksheet?: () => void;
}

export type Binding<F extends keyof ServerTaskValues> = FieldBinding<ServerTaskValues[F]>;

export interface AcquisitionSectionProps {
  concurrent: Binding<'maxConcurrentRequests'>;
  retries: Binding<'maxRetries'>;
  minPull: Binding<'minAcquisitionPullTime'>;
  maxPull: Binding<'maxAcquisitionPullTime'>;
  lag: LagFieldsProps;
}

export interface CountFieldProps {
  label: string;
  binding: FieldBinding<number | undefined>;
  limits: {min: number; max: number};
  recommended: number;
  info: string;
  optional?: string;
}

export interface LagFieldsProps {
  duration: string | undefined;
  draft: LagDraft;
  onChange: (duration: string | undefined, draft: LagDraft) => void;
  onBlur: () => void;
  error?: string;
  partErrors: Partial<Record<LagPart, string>>;
}

export interface ConnectionTestSectionProps {
  outcome: ConnectionOutcome | null;
  recheck: RecheckReason | null;
  tested: boolean;
  testing: boolean;
  cancelled: boolean;
  canTest: boolean;
  blockedReason?: string;
  onTest: () => void;
  onCancel: () => void;
}
