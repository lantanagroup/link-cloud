/** A task's status on the Dashboard, the navigation bar and the Help panel. */
export type TaskStatus = 'na' | 'ready' | 'progress' | 'attention' | 'complete';

/** What a status ring can show: a task status, or the outcome of a check. */
export type StatusIconStatus = TaskStatus | 'success' | 'failed' | 'loading';
