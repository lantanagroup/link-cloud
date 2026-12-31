import type {ReactNode} from 'react';
import type {OnboardingTaskKey} from '../../api/contracts';
import type {AutosaveStatus} from './useTaskAutosave';

export interface TaskFormLockProps {
  locked: boolean;
  children: ReactNode;
}

export interface TaskStuckAlertProps {
  kind: AutosaveStatus['kind'];
  onReload: () => void;
}

export interface ExpertsDialogProps {
  open: boolean;
  onClose: () => void;
  onMoreInHelp?: () => void;
}

export interface EditingBannerProps {
  /** 0 when only `pendingAction` is left. */
  remaining: number;
  pendingAction?: string;
  complete: boolean;
  dependents: readonly OnboardingTaskKey[];
  onUndo: () => void;
}
