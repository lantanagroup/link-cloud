import {taskKeyOf} from '../../taskProgress';
import {useOnboardingTaskDetails} from '../../useOnboardingTaskDetails';
import {taskSummary, type TaskSummary} from './summary';
import {TASK_IDS, type TaskId} from '../../taskSteps';

/** Every task's line under its name. Only open tasks come back from the BFF: nothing can be saved to a locked one. */
export function useTaskSummaries(): ReadonlyMap<TaskId, TaskSummary> {
  const {details} = useOnboardingTaskDetails();

  return new Map(TASK_IDS.map(task => [task, taskSummary(task, details.get(taskKeyOf(task)))]));
}
