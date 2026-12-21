import { RetentionInitiatedBy, RetentionRunStatus } from './retention-run.interface';

export interface RetentionRunStatusDisplay {
  label: string;
  /** The badge class, defined in styles/retention-run-status.scss. */
  class: string;
  /** True when the status needs someone's attention. */
  isProblem: boolean;
}

/**
 * Typed as complete Records, so adding a value fails the build until it is given its text rather than
 * silently showing the raw value.
 */
const STATUS_DISPLAY: Record<RetentionRunStatus, RetentionRunStatusDisplay> = {
  InProgress: { label: 'In progress', class: 'retention-run-status-inProgress', isProblem: false },
  Completed: { label: 'Completed', class: 'retention-run-status-completed', isProblem: false },
  Partial: { label: 'Partly failed', class: 'retention-run-status-partial', isProblem: true },
  Failed: { label: 'Failed', class: 'retention-run-status-failed', isProblem: true }
};

/** An unfinished status when nobody is expected to reply any more, so the work never finishes. */
const ABANDONED: RetentionRunStatusDisplay =
  { label: 'Not finished', class: 'retention-run-status-notFinished', isProblem: false };

const TRIGGER_LABELS: Record<RetentionInitiatedBy, string> = {
  Scheduled: 'Scheduled',
  Manual: 'Requested',
  SingleReport: 'Single report'
};

const WINDOW_UNITS: Record<string, string> = { Y: 'year', M: 'month', W: 'week', D: 'day' };

/** How to show a status. An unrecognized value shows as itself, so a cell is never blank. */
export function retentionRunStatusDisplay(status: RetentionRunStatus, isActive: boolean): RetentionRunStatusDisplay {
  if (status === 'InProgress' && !isActive) {
    return ABANDONED;
  }

  return STATUS_DISPLAY[status] ?? { label: status, class: 'retention-run-status-inProgress', isProblem: false };
}

/** What started the run, in words. */
export function retentionTriggerLabel(initiatedBy: RetentionInitiatedBy): string {
  return TRIGGER_LABELS[initiatedBy] ?? initiatedBy;
}

/**
 * The window in words: P3M is "3 months". A value in another form shows as it is. Only a single-report run has
 * no window, because the report was chosen by hand.
 */
export function retentionWindowLabel(window: string | null): string {
  if (!window) {
    return 'Not applicable';
  }

  const match = /^P(\d+)([YMWD])$/.exec(window);
  if (!match) {
    return window;
  }

  const count = Number(match[1]);
  const unit = WINDOW_UNITS[match[2]];

  return `${count} ${unit}${count === 1 ? '' : 's'}`;
}

/** The units a window can be requested in. The API also returns every window in one of them. */
export type RetentionWindowUnit = 'M' | 'D';

/** The parts of a window in months or days, or null for any other value. */
export function parseRetentionWindow(window: string | null): { count: number; unit: RetentionWindowUnit } | null {
  const match = /^P(\d+)([MD])$/.exec(window ?? '');

  return match ? { count: Number(match[1]), unit: match[2] as RetentionWindowUnit } : null;
}

/**
 * Whether a window is shorter than another. A month counts as 30 days, which is close enough to catch a mistake
 * such as days instead of months.
 */
export function isShorterRetentionWindow(window: string | null, other: string | null): boolean {
  const [days, otherDays] = [window, other].map(value => {
    const parsed = parseRetentionWindow(value);

    return parsed ? parsed.count * (parsed.unit === 'M' ? 30 : 1) : null;
  });

  return days !== null && otherDays !== null && days < otherDays;
}

/** What to show in place of a completion time that was not recorded. */
export function missingCompletionLabel(isActive: boolean): string {
  return isActive ? 'In progress' : 'Not completed';
}
