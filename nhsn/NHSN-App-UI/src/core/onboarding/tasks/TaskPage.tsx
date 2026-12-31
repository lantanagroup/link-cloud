import {Fragment, useState, type ReactNode} from 'react';
import {useQuery, useQueryClient} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../api/ApiClientContext';
import type {AutoSavedTaskKey, OnboardingTaskDetail, OnboardingTaskState, TaskValuesByKey} from '../../api/contracts';
import {Alert, Button, NHSNLoadingIndicator} from '../../fields';
import {ALERT_TONE, BUTTON_VARIANT, FACILITY_TASK, ONBOARDING_TASKS_QUERY_KEY, onboardingTaskQueryKey, UNSAVED_TASK_KEY} from '../../shared/appConstants';
import {useStableCallback} from '../StepChrome';

export interface TaskPageLoaded<K extends AutoSavedTaskKey> {
  task: OnboardingTaskDetail<K>;
  initialValues: TaskValuesByKey[K];
  rowVersion: string | null;
  onSaved: (tasks: OnboardingTaskState[]) => void;
  reload: () => Promise<void>;
}

export interface TaskPageProps<K extends AutoSavedTaskKey> {
  task: K;
  /** Rendered once the task's GET has resolved; mounts `useTaskForm` with what it is given. */
  children: (loaded: TaskPageLoaded<K>) => ReactNode;
}

/** Mounts the screen only after a fresh read, so it never starts from a stale cached RowVersion. */
export function TaskPage<K extends AutoSavedTaskKey>({task, children}: TaskPageProps<K>) {
  const {t} = useTranslation(['onboarding', 'common']);
  const api = useApiClient();
  const queryClient = useQueryClient();
  const [reloads, setReloads] = useState(0);
  const query = useQuery({
    queryKey: onboardingTaskQueryKey(task),
    queryFn: () => api.getOnboardingTask(task),
    refetchOnMount: 'always',
    refetchOnWindowFocus: false
  });

  if (!query.isFetchedAfterMount) {
    return <NHSNLoadingIndicator />;
  }
  if (query.isError || query.data === undefined) {
    return (
      <div className="nhsn-link__panel">
        <Alert tone={ALERT_TONE.DANGER} title={t('tasks.page.loadFailed')}>
          <Button
            label={t('common:actions.reload')}
            variant={BUTTON_VARIANT.SECONDARY}
            iconRight={null}
            disabled={query.isFetching}
            onClick={() => void query.refetch()}
          />
        </Alert>
      </div>
    );
  }

  const loaded = query.data;
  return (
    <Fragment key={`${loaded.rowVersion ?? UNSAVED_TASK_KEY}:${reloads}`}>
      {children({
        task: loaded,
        initialValues: loaded.values as TaskValuesByKey[K],
        rowVersion: loaded.rowVersion,
        onSaved: tasks => queryClient.setQueryData(ONBOARDING_TASKS_QUERY_KEY, tasks),
        reload: async () => {
          await query.refetch();
          setReloads(count => count + 1);
        }
      })}
    </Fragment>
  );
}

export function useFacilityTimeZone(): string | undefined {
  const api = useApiClient();
  const facility = useQuery({
    queryKey: onboardingTaskQueryKey(FACILITY_TASK),
    queryFn: () => api.getOnboardingTask(FACILITY_TASK),
    refetchOnMount: 'always'
  });
  return facility.data?.values.timeZone;
}

/** For evidence the BFF may have recorded without the screen hearing back; the form keeps its own values. */
export function useReadTaskEvidence<K extends AutoSavedTaskKey>(task: K) {
  const api = useApiClient();
  return useStableCallback((): Promise<OnboardingTaskDetail<K>> => api.getOnboardingTask(task));
}

/** For Undo after the screen has closed; reads first to get the current RowVersion. */
export function useRevertTask<K extends AutoSavedTaskKey>(task: K) {
  const api = useApiClient();
  const queryClient = useQueryClient();

  return useStableCallback(async (previous: Partial<TaskValuesByKey[K]>): Promise<void> => {
    const current = await api.getOnboardingTask(task);
    const saved = await api.saveOnboardingTask(task, {...(current.values as TaskValuesByKey[K]), ...previous}, current.rowVersion);
    queryClient.setQueryData(ONBOARDING_TASKS_QUERY_KEY, saved.tasks);
  });
}
