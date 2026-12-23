import {useId, useState} from 'react';
import {useTranslation} from 'react-i18next';
import type {UserInfoResponse} from '../../../api/contracts';
import {Alert, Button, PageHeader, StepCard} from '../../../fields';
import {useHelp} from '../../../help';
import type {StepCardTask, TaskStatus} from '../../../fields';
import {useNotifications} from '../../../notifications/NotificationProvider';
import {routeForTask} from '../../../routing/routes';
import {useRouter} from '../../../routing/RouterProvider';
import {
  ALERT_TONE,
  EXPERT_ICON,
  EXPERTS,
  ICON_NAME,
  NEW_BUTTON_VARIANT,
  TASK_KEY,
  TASK_STATUS,
  type SupportKind
} from '../../../shared/appConstants';
import {recheckReasons, taskProgressOf} from '../../taskProgress';
import {useOnboardingTasks} from '../../useOnboardingTasks';
import {LEARN_TOPIC, LEGEND_STATUSES, STATUS_LABEL_KEY} from './constants';
import {DashboardHeader} from './DashboardHeader';
import {DashboardLegend} from './DashboardLegend';
import {DashboardPacket} from './DashboardPacket';
import {DashboardProgress} from './DashboardProgress';
import {LearnMoreDialog} from './LearnMoreDialog';
import type {LearnTopic} from './types';
import {DASHBOARD_STEPS, TASK_IDS, TASK_SUPPORT, isStartedStatus, isStepLocked, isTaskId, nextTask, taskStatus, type TaskId} from './tasks';
import {useTaskSummaries} from './useTaskSummaries';
import './DashboardStep.css';

export interface DashboardStepProps {
  user: UserInfoResponse;
}

/** The onboarding home, on `/onboarding`: every task in its step with its state, and where to go next. */
export function DashboardStep({user}: DashboardStepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const {navigate} = useRouter();
  const {notifyInfo} = useNotifications();
  const help = useHelp();
  const tasks = useOnboardingTasks();
  const nextHeadingId = useId();
  const unavailableId = useId();
  const [learnTopic, setLearnTopic] = useState<LearnTopic | null>(null);

  const progress = tasks.data && taskProgressOf(tasks.data, Boolean(user.vendor));
  const rechecks = recheckReasons(tasks.data);
  const summaries = useTaskSummaries(progress);
  const reportStatusRoute = routeForTask(TASK_KEY.STATUS);
  const taskName = (task: TaskId) => t(`dashboard.tasks.${task}`);
  const expert = (kind: SupportKind) => ({id: kind, icon: EXPERT_ICON[kind], label: t(`dashboard.experts.${kind}`)});

  const openTask = (task: TaskId) => {
    const route = routeForTask(task);
    if (route) {
      void navigate({to: {id: route}});
    } else {
      notifyInfo(t('dashboard.notAvailableYet'));
    }
  };

  const taskNote = (task: TaskId, status: TaskStatus) => {
    if (status === TASK_STATUS.LOCKED) {
      return t(`dashboard.requires.${task}`);
    }
    const changed = rechecks.get(task);
    if (changed) {
      return t(`dashboard.recheck.${task}`, {changed: taskName(changed)});
    }
    if (status === TASK_STATUS.ATTENTION) {
      return t(STATUS_LABEL_KEY[TASK_STATUS.ATTENTION]);
    }
    const summary = summaries.get(task);
    return summary && t(summary.key, {...summary.values, interpolation: {escapeValue: false}});
  };

  const nextText = (task: TaskId, status: TaskStatus) => {
    const changed = rechecks.get(task);
    if (changed) {
      return t(`dashboard.nextRecheck.${task}`, {task: taskName(task), changed: taskName(changed)});
    }
    if (status === TASK_STATUS.ATTENTION) {
      return t('dashboard.nextAttention', {task: taskName(task)});
    }
    return isStartedStatus(status) ? t('dashboard.resume', {task: taskName(task)}) : t(`dashboard.nextLabel.${task}`);
  };

  /** In a locked step the card's lock line says what opens it, so its tasks carry no line of their own. */
  const cardTask = (task: TaskId, status: TaskStatus, next: TaskId | undefined, stepLocked: boolean): StepCardTask => ({
    id: task,
    label: taskName(task),
    linkLabel: t('dashboard.taskLink', {task: taskName(task), status: t(STATUS_LABEL_KEY[status])}),
    status,
    description: stepLocked ? undefined : taskNote(task, status),
    support: TASK_SUPPORT[task].map(expert),
    next: task === next
  });

  const renderProgress = () => {
    if (!progress) {
      if (tasks.isError && !tasks.isFetching) {
        return (
          <Alert tone={ALERT_TONE.DANGER} title={t('dashboard.loadFailed')}>
            <Button variant={NEW_BUTTON_VARIANT.SECONDARY} iconRight={null} label={t('dashboard.retry')} onClick={() => void tasks.refetch()} />
          </Alert>
        );
      }
      return (
        <div className="nhsn-link__dashboard-cards" aria-busy="true">
          {DASHBOARD_STEPS.map(def => (
            <div key={def.step} className="nhsn-link__dashboard-skeleton" aria-hidden="true">
              {def.tasks.map(task => (
                <span key={task} className="nhsn-link__dashboard-skeleton-line" />
              ))}
            </div>
          ))}
          <p className="nhsn-link__visually-hidden" role="status">
            {t('dashboard.loading')}
          </p>
        </div>
      );
    }

    const next = nextTask(progress);
    const allComplete = progress.completed.size === TASK_IDS.length;
    return (
      <>
        {next && (
          <section className="nhsn-link__dashboard-next" aria-labelledby={nextHeadingId}>
            <h2 id={nextHeadingId} className="nhsn-link__dashboard-next-heading">
              {t('dashboard.nextHeading')}
            </h2>
            <p className="nhsn-link__dashboard-next-text">{nextText(next, taskStatus(next, progress))}</p>
            <Button
              variant={NEW_BUTTON_VARIANT.SECONDARY}
              iconLeft={ICON_NAME.ARROW_RIGHT}
              iconRight={null}
              label={t('common:actions.continue')}
              onClick={() => openTask(next)}
            />
          </section>
        )}
        {allComplete && (
          <Alert tone={ALERT_TONE.SUCCESS} title={t('dashboard.complete.title')} body={t('dashboard.complete.body')}>
            <Button
              label={t('dashboard.complete.action')}
              disabled={!reportStatusRoute}
              ariaDescribedBy={reportStatusRoute ? undefined : unavailableId}
              onClick={() => openTask(TASK_KEY.STATUS)}
            />
            {!reportStatusRoute && (
              <span id={unavailableId} className="nhsn-link__dashboard-unavailable">
                {t('dashboard.notAvailableYet')}
              </span>
            )}
          </Alert>
        )}
        <div className="nhsn-link__dashboard-cards">
          {DASHBOARD_STEPS.map(def => {
            const statuses = def.tasks.map(task => taskStatus(task, progress));
            const complete = statuses.filter(status => status === TASK_STATUS.DONE).length;
            const locked = isStepLocked(def, progress);
            return (
              <StepCard
                key={def.step}
                stepLabel={t('dashboard.stepLabel', {step: def.step})}
                title={t(`dashboard.steps.${def.step}.title`)}
                description={t(def.ordered ? 'dashboard.orderedNote' : 'dashboard.anyOrderNote')}
                countLabel={locked ? t(STATUS_LABEL_KEY[TASK_STATUS.LOCKED]) : t('dashboard.stepCount', {complete, total: def.tasks.length})}
                complete={complete === def.tasks.length}
                current={next !== undefined && def.tasks.includes(next)}
                locked={locked}
                lockedReason={t(`dashboard.lockedReason.${def.step}`)}
                ordered={def.ordered}
                tasks={def.tasks.map((task, index) => cardTask(task, statuses[index], next, locked))}
                onTaskSelect={id => isTaskId(id) && openTask(id)}
                onLockedTaskSelect={id => isTaskId(id) && notifyInfo(t(`dashboard.requires.${id}`))}
              />
            );
          })}
        </div>
      </>
    );
  };

  return (
    <div className="nhsn-link__dashboard">
      <main className="nhsn-link__dashboard-main">
        <DashboardHeader />
        <PageHeader
          title={t('dashboard.title')}
          description={t('dashboard.intro')}
          aside={progress && <DashboardProgress complete={progress.completed.size} statuses={TASK_IDS.map(id => ({id, status: taskStatus(id, progress)}))} />}
        />
        {renderProgress()}
        <DashboardLegend
          expertsLabel={t('dashboard.supportLegend')}
          experts={EXPERTS.map(expert)}
          learnMoreLabel={t('dashboard.legendLearnMore')}
          onLearnMore={() => setLearnTopic(LEARN_TOPIC.EXPERTS)}
          statusesLabel={t('dashboard.statusLegend')}
          statuses={LEGEND_STATUSES.map(status => ({status, label: t(STATUS_LABEL_KEY[status])}))}
        />
        <DashboardPacket onLearnMore={() => setLearnTopic(LEARN_TOPIC.WORKSHEETS)} />
      </main>
      <LearnMoreDialog
        topic={learnTopic}
        onClose={() => setLearnTopic(null)}
        onMoreHelp={() => {
          setLearnTopic(null);
          help.open();
        }}
      />
    </div>
  );
}

export default DashboardStep;
