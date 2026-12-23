import {useTranslation} from 'react-i18next';
import {Accordion} from '../fields';
import type {AccordionItem} from '../fields';
import {ROUTES} from '../routing/routes';
import {useRouter} from '../routing/RouterProvider';
import {HELP_STEP_TASKS, I18N_NS_ONBOARDING, type TaskKey} from '../shared/appConstants';
import {HELP_ORDERED_STEPS, HELP_STEPS, HELP_TASK_DONE, HELP_TASK_FIELD, HELP_TASK_LOCKED, HELP_TEXT} from './constants';
import {useHelp} from './HelpContext';
import {useTaskStatuses} from './useTaskStatuses';

export interface StepResourcesProps {
  step: number;
}

/** What one onboarding step involves: what each task is for, when it is done, who can help, and a way into it. */
export function StepResources({step}: StepResourcesProps) {
  const {t} = useTranslation(I18N_NS_ONBOARDING);
  const {navigate} = useRouter();
  const {close} = useHelp();
  const statusOf = useTaskStatuses();

  function openTask(task: TaskKey) {
    const route = ROUTES.find(candidate => candidate.task === task);
    if (route) {
      close();
      void navigate({to: {id: route.id}});
    }
  }

  const tasks = HELP_STEP_TASKS[step] ?? [];
  const ordered = HELP_ORDERED_STEPS.includes(step);
  const isDone = (task: TaskKey) => statusOf(task) === HELP_TASK_DONE;
  // A step opens once every step before it is complete.
  const earlierStepsDone = HELP_STEPS.filter(n => n < step).every(n => (HELP_STEP_TASKS[n] ?? []).every(isDone));

  const items: AccordionItem[] = tasks.map((task, index) => {
    const label = t(HELP_TEXT.taskLabel(task));
    // As in the design: no way into a locked task, nor, in a step done in order, past an unfinished one.
    const earlierTasksDone = !ordered || tasks.slice(0, index).every(isDone);
    const canOpen =
      ROUTES.some(route => route.task === task) && statusOf(task) !== HELP_TASK_LOCKED && earlierStepsDone && earlierTasksDone;
    return {
      title: label,
      content: (
        <>
          <p className="nhsn-link__help-text">{t(HELP_TEXT.taskLead(task))}</p>
          <p className="nhsn-link__help-text">
            <strong>{t(HELP_TEXT.taskDoneLabel)}</strong> {t(HELP_TEXT.taskDone(task))}
          </p>
          <p className="nhsn-link__help-text">
            <strong>{t(HELP_TEXT.taskWhoLabel)}</strong> {t(HELP_TEXT.taskWho(task))}
          </p>
        </>
      ),
      action: canOpen ? {label: t(HELP_TEXT.goToTask, {[HELP_TASK_FIELD.TASK]: label}), onClick: () => openTask(task)} : undefined
    };
  });

  return (
    <div className="nhsn-link__help-step">
      <p className="nhsn-link__help-text">{t(HELP_TEXT.stepDescription(step))}</p>
      <Accordion items={items} />
    </div>
  );
}
