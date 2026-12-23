import type {OnboardingTaskKey} from '../../api/contracts';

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
