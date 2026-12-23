import type {AutoSavedTaskKey} from '../../../api/contracts';
import {TASK_KEY, TASK_STATUS} from '../../../shared/appConstants';
import {taskKeyOf} from '../../taskProgress';
import {useOnboardingTaskDetails} from '../../useOnboardingTaskDetails';
import {taskSummary, type TaskSummary} from './summary';
import {TASK_IDS, taskStatus, type TaskId, type TaskProgress} from '../../taskSteps';

/** The tasks whose line comes from their saved values; Test and Status say the same thing until a report exists. */
const SUMMARY_TASKS: readonly TaskId[] = [
  TASK_KEY.FACILITY,
  TASK_KEY.SERVER,
  TASK_KEY.HSLOC,
  TASK_KEY.ENCOUNTER,
  TASK_KEY.POI,
  TASK_KEY.IDENTITY,
  TASK_KEY.MRN
];

/** Every task's line under its name. Only open tasks are read: nothing can be saved to a locked one. */
export function useTaskSummaries(progress: TaskProgress | undefined): ReadonlyMap<TaskId, TaskSummary> {
  const open = progress ? SUMMARY_TASKS.filter(task => taskStatus(task, progress) !== TASK_STATUS.LOCKED) : [];
  const details = useOnboardingTaskDetails(open.map(task => taskKeyOf(task) as AutoSavedTaskKey));

  return new Map(
    TASK_IDS.map(task => [task, taskSummary(task, details.get(taskKeyOf(task) as AutoSavedTaskKey))])
  );
}
