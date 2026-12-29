import {useId} from 'react';
import {Chip} from './Chip';
import {Icon} from './Icon';
import {Button} from './Button';
import type {IconName} from './icons';
import type {TaskStatus} from '../shared/appConstants';
import {
  BUTTON_KIND,
  CHIP_TONE,
  TASK_STATUS,
  FIELD_ID_SUFFIX,
  ICON_NAME,
  ID_SEPARATOR,
  STEP_CARD_ICON_SIZE,
  STEP_CARD_SUPPORT_ICON_SIZE
} from '../shared/appConstants';
import './StepCard.css';

/** An expert who usually helps with a task, drawn as an icon after its name. */
export interface StepCardSupport {
  /** Stable, from the data; also the list key. */
  id: string;
  icon: IconName;
  /** Already translated, for example "Needs IT/EHR technical staff"; read out in place of the icon. */
  label: string;
}

export interface StepCardTask {
  /** Stable, from the data; also the list key. */
  id: string;
  /** Already translated. */
  label: string;
  status: TaskStatus;
  /** Already translated name of the task's link: `label` then its state, for example "Map Location Codes, In Progress". */
  linkLabel: string;
  /** Already translated line under the name, for example "Opens when Step 1 is complete". */
  description?: string;
  support?: StepCardSupport[];
  /** The task the user should open next: its name in the primary colour. */
  next?: boolean;
}

export interface StepCardProps {
  /** Already translated, for example "STEP 1". */
  stepLabel: string;
  /** Already translated. */
  title: string;
  /** Already translated. */
  description?: string;
  /** Already translated, for example "2 of 2 complete". */
  countLabel: string;
  /** Shows the count in green, with a check. */
  complete?: boolean;
  /** The step the user should work on next: outlined in the primary colour. */
  current?: boolean;
  /** Not open yet: greyed, with its tasks not clickable, and `countLabel` shown with a lock. */
  locked?: boolean;
  /** Already translated, for example "Opens when Step 1 is complete". */
  lockedReason?: string;
  /** Draws the line between task marks, for tasks done in order. */
  ordered?: boolean;
  readOnly?: boolean;
  tasks: StepCardTask[];
  onTaskSelect: (taskId: string) => void;
  /** A locked task was selected; it does not open. */
  onLockedTaskSelect?: (taskId: string) => void;
}

/** The dashboard's step card: the step's tasks, each with its state, as links into the task. */
export function StepCard({
  stepLabel,
  title,
  description,
  countLabel,
  complete = false,
  current = false,
  locked = false,
  lockedReason,
  ordered = false,
  readOnly = false,
  tasks,
  onTaskSelect,
  onLockedTaskSelect
}: StepCardProps) {
  const headingId = useId();
  const stateClass = current ? ' nhsn-link__ds-step-card--current' : locked ? ' nhsn-link__ds-step-card--locked' : '';

  return (
    <article className={`nhsn-link__ds-step-card${stateClass}`} aria-labelledby={headingId}>
      <div className="nhsn-link__ds-step-card-top">
        <span className="nhsn-link__ds-step-card-step">{stepLabel}</span>
        <Chip
          label={countLabel}
          tone={complete ? CHIP_TONE.SUCCESS : CHIP_TONE.NEUTRAL}
          icon={locked ? ICON_NAME.LOCK : complete ? ICON_NAME.CHECK : undefined}
        />
      </div>
      <h2 id={headingId} className="nhsn-link__ds-step-card-title nhsn-link__truncate" title={title}>
        {title}
      </h2>
      {description && <p className="nhsn-link__ds-step-card-description">{description}</p>}
      {locked && lockedReason && (
        <p className="nhsn-link__ds-step-card-why">
          <Icon name={ICON_NAME.LOCK} size={STEP_CARD_ICON_SIZE} />
          {lockedReason}
        </p>
      )}
      <ol
        className={ordered ? 'nhsn-link__ds-step-card-tasks nhsn-link__ds-step-card-tasks--ordered' : 'nhsn-link__ds-step-card-tasks'}
        aria-labelledby={headingId}>
        {tasks.map(task => {
          const unavailable = locked || task.status === TASK_STATUS.LOCKED;
          const detailId = `${headingId}${ID_SEPARATOR}${task.id}${FIELD_ID_SUFFIX.DETAIL}`;
          const taskClass = [
            'nhsn-link__ds-step-card-task',
            unavailable && 'nhsn-link__ds-step-card-task--unavailable',
            task.next && 'nhsn-link__ds-step-card-task--next'
          ];
          return (
            <li key={task.id} className={taskClass.filter(Boolean).join(' ')}>
              <Icon status={task.status} />
              <span className="nhsn-link__ds-step-card-text">
                <span className="nhsn-link__ds-step-card-name">
                  {readOnly ? (
                    <span className="nhsn-link__ds-step-card-label">
                      <span className="nhsn-link__truncate" title={task.label} aria-hidden="true">
                        {task.label}
                      </span>
                      <span className="nhsn-link__visually-hidden">{task.linkLabel}</span>
                    </span>
                  ) : (
                    <Button
                      kind={BUTTON_KIND.TASK}
                      className="nhsn-link__ds-step-card-link"
                      label={task.label}
                      ariaLabel={task.linkLabel}
                      unavailable={unavailable}
                      ariaDescribedBy={task.description && detailId}
                      onClick={() => onTaskSelect(task.id)}
                      onUnavailableClick={onLockedTaskSelect && (() => onLockedTaskSelect(task.id))}>
                      <span className="nhsn-link__truncate" title={task.label}>
                        {task.label}
                      </span>
                    </Button>
                  )}
                  {task.support && task.support.length > 0 && (
                    <span className="nhsn-link__ds-step-card-support">
                      {task.support.map(expert => (
                        <span key={expert.id} className="nhsn-link__ds-step-card-expert">
                          <Icon name={expert.icon} size={STEP_CARD_SUPPORT_ICON_SIZE} />
                          <span className="nhsn-link__visually-hidden">{expert.label}</span>
                        </span>
                      ))}
                    </span>
                  )}
                </span>
                {task.description && (
                  <span id={detailId} className="nhsn-link__ds-step-card-detail">
                    {task.description}
                  </span>
                )}
              </span>
            </li>
          );
        })}
      </ol>
    </article>
  );
}
