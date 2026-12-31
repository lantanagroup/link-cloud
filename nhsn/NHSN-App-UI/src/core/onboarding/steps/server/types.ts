import type {ReactNode} from 'react';
import type {OnboardingTaskDetail, OnboardingTaskState, ServerTaskValues} from '../../../api/contracts';
import type {FieldBinding} from '../../tasks/useTaskForm';
import type {SERVER_TASK} from '../../../shared/appConstants';
import type {LAG_PARTS, PULL_WINDOW, RECHECK} from './constants';

export type LagPart = (typeof LAG_PARTS)[number];

export type LagParts = Record<LagPart, number>;

export type LagDraft = Partial<Record<LagPart, number | ''>>;

export interface ErrorMessageKey {
  key: string;
  values?: Record<string, number>;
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

export interface ConnectionTestRun {
  controller: AbortController;
  /** The RowVersion the test was sent with; undefined until it is sent. */
  sentVersion?: string | null;
  tooLate?: boolean;
}

export interface ServerStepProps {
  facilityId: string;
  /** The onboarding header, above the page title. */
  header?: ReactNode;
  task: OnboardingTaskDetail<typeof SERVER_TASK>;
  onSaved: (tasks: OnboardingTaskState[]) => void;
  onReload: () => void;
  onMoreInHelp?: () => void;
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
  /** The user cancelled, but the test had already finished and its result stands. */
  cancelledTooLate: boolean;
  canTest: boolean;
  blockedReason?: string;
  onTest: () => void;
  onCancel: () => void;
}
