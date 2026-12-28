import {useId, useRef} from 'react';
import {useQuery} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../../api/ApiClientContext';
import type {UserInfoResponse} from '../../../api/contracts';
import {Alert, Button, NHSNLoadingIndicator, PageHeader} from '../../../fields';
import {useHelp} from '../../../help';
import {ROUTE_ID} from '../../../routing/constants';
import {useRouter} from '../../../routing/RouterProvider';
import {ALERT_TONE, BUTTON_SIZE, BUTTON_VARIANT, ICON_NAME, QUERY_KEYS, TASK_KEY, TASK_STATUS} from '../../../shared/appConstants';
import {SAVED_TIME_FORMAT} from '../../header/constants';
import {useSaveStatus} from '../../SaveStatusContext';
import {RAIL_STATUS_LABEL_KEY} from '../../taskLayout/constants';
import {taskKeyOf, taskProgressOf} from '../../taskProgress';
import {DASHBOARD_STEPS, TASK_IDS, isTaskId, taskStatus, type TaskId} from '../../taskSteps';
import {useOnboardingTaskDetails} from '../../useOnboardingTaskDetails';
import {useOnboardingTasks} from '../../useOnboardingTasks';
import {useOpenTask} from '../../useOpenTask';
import {
  REPORTS_PAGE,
  REPORTS_SECTION,
  RESULTS_STEP,
  SECTION_OF_TASK,
  SUMMARY_SCROLL,
  SUMMARY_STATS,
  SUMMARY_VALUE_TASKS,
  WORKBOOK_HELP_TAB
} from './constants';
import {summaryContext, summarySections} from './sections';
import type {SummarySection} from './types';
import {SummaryCard} from './SummaryCard';
import {SummaryFields} from './SummaryFields';
import {SummaryNav, type SummaryNavGroup} from './SummaryNav';
import {SummaryReports} from './SummaryReports';
import './SummaryStep.css';

export interface SummaryStepProps {
  user: UserInfoResponse;
}

export function SummaryStep({user}: SummaryStepProps) {
  const {t} = useTranslation(['onboarding', 'common']);
  const api = useApiClient();
  const {navigate} = useRouter();
  const openTask = useOpenTask();
  const help = useHelp();
  const {savedAt} = useSaveStatus();
  const tasks = useOnboardingTasks();
  const exportReasonId = useId();
  const cards = useRef(new Map<string, HTMLElement>());

  const progress = tasks.data && taskProgressOf(tasks.data, Boolean(user.vendor));
  const taskDetails = useOnboardingTaskDetails();
  const details = new Map(TASK_IDS.map(task => [task, taskDetails.details.get(taskKeyOf(task))]));
  const timeZones = useQuery({queryKey: [QUERY_KEYS.TIMEZONES], queryFn: () => api.getTimezones(), staleTime: Infinity});
  const testOpen = progress !== undefined && taskStatus(TASK_KEY.TEST, progress) !== TASK_STATUS.LOCKED;
  const reports = useQuery({queryKey: [QUERY_KEYS.REPORTS], queryFn: () => api.listReports(REPORTS_PAGE), enabled: testOpen});

  const input = {user, details, timeZones: timeZones.data};
  const context = summaryContext(input);
  const taskName = (task: TaskId) => t(`dashboard.tasks.${task}`);
  const stepTitle = (step: number) => t('configSummary.stepGroup', {step, title: t(`dashboard.steps.${step}.title`)});

  const cardRef = (id: string) => (element: HTMLElement | null) => {
    if (element) {
      cards.current.set(id, element);
    } else {
      cards.current.delete(id);
    }
  };

  const showSection = (id: string) => {
    const card = cards.current.get((isTaskId(id) && SECTION_OF_TASK[id]) || id);
    card?.focus({preventScroll: true});
    card?.scrollIntoView(SUMMARY_SCROLL);
  };

  const retryAlert = (title: string, onRetry: () => void) => (
    <Alert tone={ALERT_TONE.DANGER} title={title}>
      <Button variant={BUTTON_VARIANT.SECONDARY} iconRight={null} label={t('configSummary.retry')} onClick={onRetry} />
    </Alert>
  );

  const taskLoadFailed = t('configSummary.taskLoadFailed');

  const cardBody = (section: SummarySection, locked: boolean) => {
    if (locked) {
      return <p className="nhsn-link__summary-locked">{t('configSummary.locked', {reason: t(`dashboard.requires.${section.task}`)})}</p>;
    }
    if (SUMMARY_VALUE_TASKS.includes(section.task)) {
      if (taskDetails.failed) {
        return <p className="nhsn-link__summary-empty">{taskLoadFailed}</p>;
      }
      if (taskDetails.loading) {
        return <p className="nhsn-link__summary-empty">{t('configSummary.taskLoading')}</p>;
      }
      if (details.get(section.task)?.values === null) {
        return retryAlert(taskLoadFailed, taskDetails.retry);
      }
    }
    return (
      <SummaryFields
        rows={section.rows}
        tables={section.tables}
        notSetLabel={t('configSummary.notSet')}
        emptyTableLabel={t('configSummary.nothingAdded')}
      />
    );
  };

  const header = (
    <PageHeader
      title={t('steps.summary')}
      crumbs={{
        ariaLabel: t('configSummary.crumbs'),
        items: [{label: t('configSummary.home'), onClick: () => void navigate({to: {id: ROUTE_ID.DASHBOARD}})}, {label: t('steps.summary')}]
      }}
      description={
        savedAt
          ? t('configSummary.contextSaved', {details: context, time: savedAt, formatParams: {time: SAVED_TIME_FORMAT}, interpolation: {escapeValue: false}})
          : t('configSummary.context', {details: context, interpolation: {escapeValue: false}})
      }
      note={t('configSummary.note')}
      aside={
        <div className="nhsn-link__summary-actions">
          <div className="nhsn-link__summary-action-buttons">
            <Button
              iconLeft={ICON_NAME.DOWNLOAD}
              iconRight={null}
              label={t('configSummary.export')}
              disabled
              ariaDescribedBy={exportReasonId}
              onClick={() => undefined}
            />
            <Button
              variant={BUTTON_VARIANT.TERTIARY}
              iconLeft={ICON_NAME.FILE}
              iconRight={null}
              label={t('configSummary.workbook')}
              onClick={() => help.open({view: WORKBOOK_HELP_TAB})}
            />
          </div>
          <span id={exportReasonId} className="nhsn-link__summary-unavailable">
            {t('configSummary.exportUnavailable')}
          </span>
        </div>
      }
    />
  );

  const body = () => {
    if (!progress) {
      return tasks.isError && !tasks.isFetching ? (
        retryAlert(t('configSummary.loadFailed'), () => void tasks.refetch())
      ) : (
        <div aria-busy="true">
          <NHSNLoadingIndicator />
          <p className="nhsn-link__visually-hidden" role="status">
            {t('configSummary.loading')}
          </p>
        </div>
      );
    }

    const statuses = TASK_IDS.map(task => taskStatus(task, progress));
    const navGroups: SummaryNavGroup[] = [
      ...DASHBOARD_STEPS.map(def => ({
        id: String(def.step),
        title: stepTitle(def.step),
        items: def.tasks.map(task => ({id: task, label: taskName(task), status: taskStatus(task, progress)}))
      })),
      {
        id: REPORTS_SECTION,
        title: t('configSummary.results'),
        items: [{id: REPORTS_SECTION, label: t('configSummary.reports.title'), icon: ICON_NAME.FILE}]
      }
    ];

    return (
      <>
        <p className="nhsn-link__summary-stats">
          <span>
            <b>{progress.completed.size}</b>
            {t('configSummary.stats.complete', {total: TASK_IDS.length})}
          </span>
          {SUMMARY_STATS.map(stat => {
            const total = statuses.filter(status => stat.statuses.includes(status)).length;
            return (
              total > 0 && (
                <span key={stat.id}>
                  <b className={stat.className}>{total}</b> {t(stat.labelKey)}
                </span>
              )
            );
          })}
        </p>
        {taskDetails.failed && retryAlert(t('configSummary.detailsLoadFailed'), taskDetails.retry)}
        <div className="nhsn-link__summary-grid">
          <SummaryNav ariaLabel={t('configSummary.navLabel')} groups={navGroups} onSelect={showSection} />
          <div className="nhsn-link__summary-cards">
            {summarySections(input, t).map(section => {
              const status = taskStatus(section.task, progress);
              const locked = status === TASK_STATUS.LOCKED;
              return (
                <SummaryCard
                  key={section.task}
                  ref={cardRef(section.task)}
                  title={taskName(section.task)}
                  status={{status, label: t(RAIL_STATUS_LABEL_KEY[status])}}
                  locked={locked}
                  action={
                    !locked && (
                      <Button
                        variant={BUTTON_VARIANT.SECONDARY}
                        size={BUTTON_SIZE.SM}
                        iconLeft={ICON_NAME.EDIT}
                        iconRight={null}
                        label={t('configSummary.edit')}
                        ariaLabel={t('configSummary.editLabel', {task: taskName(section.task)})}
                        onClick={() => openTask(section.task)}
                      />
                    )
                  }>
                  {cardBody(section, locked)}
                </SummaryCard>
              );
            })}
            <SummaryReports
              ref={cardRef(REPORTS_SECTION)}
              overline={stepTitle(RESULTS_STEP)}
              reports={reports.data?.items}
              loading={reports.isLoading}
              failed={reports.isError}
              onRetry={() => void reports.refetch()}
              onOpenStatus={() => openTask(TASK_KEY.STATUS)}
            />
          </div>
        </div>
      </>
    );
  };

  return (
    <div className="nhsn-link__summary">
      <main className="nhsn-link__summary-main">
        {header}
        {body()}
      </main>
    </div>
  );
}
