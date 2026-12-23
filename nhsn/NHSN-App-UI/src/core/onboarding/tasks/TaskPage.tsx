import {Fragment, useState, type ReactNode} from 'react';
import {useQuery} from '@tanstack/react-query';
import {useTranslation} from 'react-i18next';
import {useApiClient} from '../../api/ApiClientContext';
import type {AutoSavedTaskKey, TaskValuesByKey} from '../../api/contracts';
import {Alert, Button, NHSNLoadingIndicator} from '../../fields';
import {NEW_BUTTON_VARIANT, onboardingTaskQueryKey} from '../../shared/appConstants';

export interface TaskPageLoaded<K extends AutoSavedTaskKey> {
  initialValues: TaskValuesByKey[K];
  rowVersion: string | null;
  /** Reads the task again and remounts the form on what the BFF holds now (after a conflict). */
  reload: () => Promise<void>;
}

export interface TaskPageProps<K extends AutoSavedTaskKey> {
  task: K;
  /** Rendered once the task's GET has resolved; mounts `useTaskForm` with what it is given. */
  children: (loaded: TaskPageLoaded<K>) => ReactNode;
}

/**
 * The one place an auto-saved task screen loads its task. Mounts the screen's form only after the
 * GET has resolved, so `useTaskForm` and `useTaskAutosave` always start from the BFF's values and RowVersion.
 */
export function TaskPage<K extends AutoSavedTaskKey>({task, children}: TaskPageProps<K>) {
  const {t} = useTranslation('onboarding');
  const api = useApiClient();
  const [reloads, setReloads] = useState(0);
  const query = useQuery({
    queryKey: onboardingTaskQueryKey(task),
    queryFn: () => api.getOnboardingTask(task),
    gcTime: 0,
    refetchOnWindowFocus: false
  });

  if (query.isPending) {
    return <NHSNLoadingIndicator />;
  }
  if (query.isError) {
    return (
      <div className="nhsn-link__panel">
        <Alert tone="danger" title={t('tasks.loadFailed')}>
          <Button label={t('tasks.retry')} variant={NEW_BUTTON_VARIANT.SECONDARY} iconRight={null} onClick={() => void query.refetch()} />
        </Alert>
      </div>
    );
  }

  const {values, rowVersion} = query.data;
  return (
    <Fragment key={`${rowVersion ?? 'new'}:${reloads}`}>
      {children({
        initialValues: values as TaskValuesByKey[K],
        rowVersion,
        reload: async () => {
          await query.refetch();
          setReloads(count => count + 1);
        }
      })}
    </Fragment>
  );
}
