import {useId} from 'react';
import './TaskRail.css';
import {Button} from './Button';
import type {TaskStatus} from '../shared/appConstants';
import {Icon} from './Icon';
import {
  BUTTON_KIND,
  TASK_STATUS,
  COUNT_SEPARATOR,
  ICON_NAME,
  ID_SEPARATOR,
  TASK_RAIL_ICON_SIZE,
  TASK_RAIL_SEGMENT_CLASS
} from '../shared/appConstants';

export interface TaskRailTask {
  /** Stable, from the data; also the list key. */
  id: string;
  /** Already translated. */
  label: string;
  status: TaskStatus;
  /** Already translated, for example "Complete" or "2 errors to fix". */
  statusLabel: string;
}

export interface TaskRailGroup {
  id: string;
  /** The step number, shown alone while the rail is collapsed. */
  number: number;
  /** Already translated, for example "Step 1 · Facility Details and Connections". */
  title: string;
  /** Already translated, for example "2/2". */
  countLabel: string;
  /** Already translated, for example "Opens when Step 1 is complete". */
  lockedReason?: string;
  tasks: TaskRailTask[];
}

export interface TaskRailLegendItem {
  id: string;
  count?: number;
  label: string;
}

export interface TaskRailProgress {
  title: string;
  complete: number;
  total: number;
  /** Already translated, for example "tasks complete". */
  label: string;
  legend: TaskRailLegendItem[];
}

export interface TaskRailProps {
  /** Already translated. Names the navigation, for example "Onboarding tasks". */
  ariaLabel: string;
  groups: TaskRailGroup[];
  currentTaskId: string;
  progress: TaskRailProgress;
  /** Icons only; every name stays available to screen readers. */
  collapsed: boolean;
  onCollapsedChange: (collapsed: boolean) => void;
  /** Already translated, for example "Collapse the task list". */
  collapseLabel: string;
  /** Already translated, for example "Expand the task list". */
  expandLabel: string;
  onSelect: (taskId: string) => void;
}

/** The task pages' left rail: progress, then each step's tasks with their state. */
export function TaskRail({
  ariaLabel,
  groups,
  currentTaskId,
  progress,
  collapsed,
  onCollapsedChange,
  collapseLabel,
  expandLabel,
  onSelect
}: TaskRailProps) {
  const id = useId();
  const tasks = groups.flatMap(group => group.tasks);

  return (
    <nav aria-label={ariaLabel} className={collapsed ? 'nhsn-link__ds-task-rail nhsn-link__ds-task-rail--collapsed' : 'nhsn-link__ds-task-rail'}>
      <Button
        kind={BUTTON_KIND.ICON}
        icon={ICON_NAME.PANEL}
        iconSize={TASK_RAIL_ICON_SIZE}
        label={collapsed ? expandLabel : collapseLabel}
        ariaExpanded={!collapsed}
        onClick={() => onCollapsedChange(!collapsed)}
      />
      <div className="nhsn-link__ds-task-rail-progress">
        <p className="nhsn-link__visually-hidden">{progress.title}</p>
        <p className="nhsn-link__ds-task-rail-count">
          <b>{progress.complete}</b>
          <span className="nhsn-link__ds-task-rail-hideable">{`${COUNT_SEPARATOR}${progress.total} `}</span>
          <span className="nhsn-link__ds-task-rail-hideable">{progress.label}</span>
        </p>
        <div className="nhsn-link__ds-task-rail-segments" aria-hidden="true">
          {tasks.map(task => (
            <i key={task.id} className={TASK_RAIL_SEGMENT_CLASS[task.status]} />
          ))}
        </div>
        {progress.legend.length > 0 && (
          <p className="nhsn-link__ds-task-rail-hideable nhsn-link__ds-task-rail-legend">
            {progress.legend.map(item => (
              <span key={item.id}>
                {item.count !== undefined && <b>{item.count}</b>} {item.label}
              </span>
            ))}
          </p>
        )}
      </div>
      {groups.map(group => (
        <div key={group.id} className="nhsn-link__ds-task-rail-group">
          <p className="nhsn-link__ds-task-rail-group-head">
            <span className="nhsn-link__ds-task-rail-group-number" aria-hidden="true">
              {group.number}
            </span>
            <span
              id={`${id}${ID_SEPARATOR}${group.id}`}
              className="nhsn-link__ds-task-rail-hideable nhsn-link__ds-task-rail-group-title nhsn-link__truncate"
              title={group.title}>
              {group.title}
            </span>
            <span className="nhsn-link__ds-task-rail-hideable">{group.countLabel}</span>
          </p>
          {group.lockedReason && <p className="nhsn-link__ds-task-rail-hideable nhsn-link__ds-task-rail-group-why">{group.lockedReason}</p>}
          <ol className="nhsn-link__ds-task-rail-tasks" aria-labelledby={`${id}${ID_SEPARATOR}${group.id}`}>
            {group.tasks.map(task => {
              const current = task.id === currentTaskId;
              const locked = task.status === TASK_STATUS.LOCKED;
              const statusHidden = locked && group.lockedReason !== undefined;
              return (
                <li key={task.id}>
                  <Button
                    kind={BUTTON_KIND.TASK}
                    className={current ? 'nhsn-link__ds-task-rail-task nhsn-link__ds-task-rail-task--current' : 'nhsn-link__ds-task-rail-task'}
                    label={task.label}
                    current={current}
                    unavailable={locked}
                    onClick={() => onSelect(task.id)}>
                    <Icon status={task.status} />
                    <span className="nhsn-link__ds-task-rail-hideable nhsn-link__ds-task-rail-task-text">
                      <span className="nhsn-link__ds-task-rail-task-name nhsn-link__truncate" title={task.label}>
                        {task.label}
                      </span>{' '}
                      <span className={statusHidden ? 'nhsn-link__visually-hidden' : 'nhsn-link__ds-task-rail-task-status'}>{task.statusLabel}</span>
                    </span>
                  </Button>
                </li>
              );
            })}
          </ol>
        </div>
      ))}
    </nav>
  );
}
