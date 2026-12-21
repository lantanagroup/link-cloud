import {useId} from 'react';
import {Chip} from './Chip';
import {Icon} from './Icon';
import {Button} from './Button';
import {describedBy} from './fieldProps';
import type {TaskStatus} from '../shared/appConstants';
import {BUTTON_KIND, CHIP_TONE, TASK_STATUS, FIELD_ID_SUFFIX, ICON_NAME, ID_SEPARATOR, STEP_CARD_ICON_SIZE} from '../shared/appConstants';

export interface StepCardTask {
  /** Stable, from the data; also the list key. */
  id: string;
  /** Already translated. */
  label: string;
  status: TaskStatus;
  /** Already translated, for example "Not started"; read out, as the mark shows it on screen. */
  statusLabel: string;
  /** Already translated line under the name, for example "Facility and time zone". */
  description?: string;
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
  /** Shows the count in green. */
  complete?: boolean;
  /** The step the user should work on next: outlined in the primary colour. */
  current?: boolean;
  /** Not open yet: greyed, with its tasks not clickable, and `countLabel` shown with a lock. */
  locked?: boolean;
  /** Already translated, for example "Opens when Step 1 is complete". */
  lockedReason?: string;
  /** Draws the line between task marks, for tasks done in order. */
  ordered?: boolean;
  tasks: StepCardTask[];
  onTaskSelect: (taskId: string) => void;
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
  tasks,
  onTaskSelect
}: StepCardProps) {
  const headingId = useId();
  const stateClass = current ? ' nhsn-link__ds-step-card--current' : locked ? ' nhsn-link__ds-step-card--locked' : '';

  return (
    <article className={`nhsn-link__ds-step-card${stateClass}`} aria-labelledby={headingId}>
      <div className="nhsn-link__ds-step-card-top">
        <span className="nhsn-link__ds-step-card-step">{stepLabel}</span>
        <Chip label={countLabel} tone={complete ? CHIP_TONE.SUCCESS : CHIP_TONE.NEUTRAL} icon={locked ? ICON_NAME.LOCK : undefined} />
      </div>
      <h2 id={headingId} className="nhsn-link__ds-step-card-title">
        {title}
      </h2>
      {description && <p className="nhsn-link__ds-step-card-description">{description}</p>}
      {locked && lockedReason && (
        <p className="nhsn-link__ds-step-card-why">
          <Icon name={ICON_NAME.LOCK} size={STEP_CARD_ICON_SIZE} />
          {lockedReason}
        </p>
      )}
      <ol className={ordered ? 'nhsn-link__ds-step-card-tasks nhsn-link__ds-step-card-tasks--ordered' : 'nhsn-link__ds-step-card-tasks'}>
        {tasks.map(task => {
          const unavailable = locked || task.status === TASK_STATUS.LOCKED;
          const statusId = `${headingId}${ID_SEPARATOR}${task.id}`;
          const detailId = `${statusId}${FIELD_ID_SUFFIX.DETAIL}`;
          return (
            <li key={task.id} className="nhsn-link__ds-step-card-task">
              <Icon status={task.status} />
              <span className="nhsn-link__ds-step-card-text">
                <Button
                  kind={BUTTON_KIND.TASK}
                  className="nhsn-link__ds-step-card-link"
                  label={task.label}
                  unavailable={unavailable}
                  ariaDescribedBy={describedBy(statusId, task.description && detailId)}
                  onClick={() => onTaskSelect(task.id)}
                />
                <span id={statusId} className="nhsn-link__visually-hidden">
                  {task.statusLabel}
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
