import {useState, type ReactNode} from 'react';
import {useTranslation} from 'react-i18next';
import type {UserInfoResponse} from '../../api/contracts';
import {TaskRail} from '../../fields';
import {getRoute} from '../../routing/routes';
import {useRouter} from '../../routing/RouterProvider';
import {OnboardingHeader} from '../header/OnboardingHeader';
import {TaskFooterHost} from '../TaskFooterHost';
import {recheckReasons, taskProgressOf} from '../taskProgress';
import {isTaskId} from '../taskSteps';
import {useOnboardingTasks} from '../useOnboardingTasks';
import {useOpenTask} from '../useOpenTask';
import {taskRailGroups, taskRailProgress} from './taskRail';
import './TaskLayout.css';

export interface TaskLayoutProps {
  user: UserInfoResponse;
  children: ReactNode;
}

export function TaskLayout({user, children}: TaskLayoutProps) {
  const {t} = useTranslation('onboarding');
  const {route} = useRouter();
  const tasks = useOnboardingTasks();
  const openTask = useOpenTask();
  const [collapsed, setCollapsed] = useState(false);

  const current = getRoute(route.id).task;
  const progress = tasks.data && taskProgressOf(tasks.data, Boolean(user.vendor));

  return (
    <div className="nhsn-link__task-layout">
      <div className="nhsn-link__task-layout-page">
        <OnboardingHeader user={user} />
        <div className={collapsed ? 'nhsn-link__task-layout-body nhsn-link__task-layout-body--collapsed' : 'nhsn-link__task-layout-body'}>
          {progress && (
            <div className="nhsn-link__task-layout-rail">
              <TaskRail
                ariaLabel={t('taskRail.ariaLabel')}
                groups={taskRailGroups(progress, recheckReasons(tasks.data), t)}
                currentTaskId={current ?? ''}
                progress={taskRailProgress(progress, t)}
                collapsed={collapsed}
                onCollapsedChange={setCollapsed}
                collapseLabel={t('taskRail.collapse')}
                expandLabel={t('taskRail.expand')}
                onSelect={id => isTaskId(id) && id !== current && openTask(id)}
              />
            </div>
          )}
          <main className="nhsn-link__task-layout-main">
            {children}
            <TaskFooterHost />
          </main>
        </div>
      </div>
    </div>
  );
}
